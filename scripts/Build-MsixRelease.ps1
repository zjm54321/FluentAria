[CmdletBinding()]
param(
    [ValidateSet('x64', 'ARM64')][string]$Platform = 'x64',
    [string]$Configuration = 'Release',
    [string]$CertificateThumbprint,
    [string]$MSBuildPath,
    [string]$WindowsSdkBin,
    [string]$OutputDirectory = 'artifacts/release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$Platform = if ($Platform -ieq 'ARM64') { 'ARM64' } else { 'x64' }
$architecture = $Platform.ToLowerInvariant()
$projectDirectory = Join-Path $root 'src/FluentAria.App'
if (-not [IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory = Join-Path $root $OutputDirectory }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory).TrimEnd('\', '/')
if (-not $OutputDirectory -or $OutputDirectory -eq [IO.Path]::GetPathRoot($OutputDirectory).TrimEnd('\', '/') -or
    $root.Equals($OutputDirectory, [StringComparison]::OrdinalIgnoreCase) -or
    $root.StartsWith($OutputDirectory + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'OutputDirectory must not be the repository root, a filesystem root, or an ancestor of the repository.'
}
$publish = Join-Path $OutputDirectory 'publish'
$layout = Join-Path $OutputDirectory 'layout'

if (-not $MSBuildPath) {
    $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
    if (-not (Test-Path -LiteralPath $vswhere -PathType Leaf)) { throw 'Visual Studio vswhere.exe is missing; pass -MSBuildPath.' }
    $MSBuildPath = & $vswhere -latest -products '*' -requires Microsoft.Component.MSBuild -find 'MSBuild\**\Bin\MSBuild.exe' | Select-Object -First 1
}
if (-not $MSBuildPath -or -not (Test-Path -LiteralPath $MSBuildPath -PathType Leaf)) { throw 'Visual Studio MSBuild is required; pass -MSBuildPath.' }
if (-not $WindowsSdkBin) {
    $sdkRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10/bin'
    $versions = @(Get-ChildItem -LiteralPath $sdkRoot -Directory | Where-Object { $_.Name -match '^\d+(\.\d+){3}$' } | Sort-Object { [version]$_.Name } -Descending)
    foreach ($directory in $versions) {
        $candidate = Join-Path $directory.FullName 'x64'
        if ((Test-Path -LiteralPath (Join-Path $candidate 'makeappx.exe') -PathType Leaf) -and
            (Test-Path -LiteralPath (Join-Path $candidate 'signtool.exe') -PathType Leaf)) { $WindowsSdkBin = $candidate; break }
    }
}
if (-not $WindowsSdkBin -or -not (Test-Path -LiteralPath (Join-Path $WindowsSdkBin 'makeappx.exe') -PathType Leaf) -or
    -not (Test-Path -LiteralPath (Join-Path $WindowsSdkBin 'signtool.exe') -PathType Leaf)) {
    throw 'Windows SDK x64 makeappx.exe and signtool.exe are required; pass -WindowsSdkBin.'
}

[xml]$sourceManifest = Get-Content -LiteralPath (Join-Path $projectDirectory 'Package.appxmanifest') -Raw
$sourceIdentity = $sourceManifest.Package.Identity
if ($sourceIdentity.Name -cne 'FluentAria' -or $sourceIdentity.Publisher -cne 'CN=FluentAria') { throw 'Source package identity must be FluentAria, published by CN=FluentAria.' }
if ([string]$sourceIdentity.Version -notmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Source manifest must contain a four-part package version.' }
$cert = $null
if ($CertificateThumbprint) {
    $CertificateThumbprint = ($CertificateThumbprint -replace '\s', '').ToUpperInvariant()
    if ($CertificateThumbprint -notmatch '^[0-9A-F]{40}$') { throw 'Invalid signing certificate thumbprint.' }
    $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$CertificateThumbprint"
    if (-not $cert.HasPrivateKey -or $cert.Subject -cne 'CN=FluentAria' -or (Get-Date) -lt $cert.NotBefore -or (Get-Date) -gt $cert.NotAfter) {
        throw 'Signing certificate must have a private key, be currently valid, and have subject CN=FluentAria.'
    }
}

function Reset-OutputChild([string]$Name) {
    $path = Join-Path $OutputDirectory $Name
    if (Test-Path -LiteralPath $path) {
        $items = @((Get-Item -LiteralPath $path)) + @(Get-ChildItem -LiteralPath $path -Recurse -Force)
        if (@($items | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw "Refusing to clean a directory containing a reparse point: $path" }
        Write-Host "Cleaning build output: $path"
        Remove-Item -LiteralPath $path -Recurse -Force
    }
    [void][IO.Directory]::CreateDirectory($path)
}
if ((Test-Path -LiteralPath $OutputDirectory) -and ((Get-Item -LiteralPath $OutputDirectory).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
    throw 'OutputDirectory must not be a reparse point.'
}
[void][IO.Directory]::CreateDirectory($OutputDirectory)
Reset-OutputChild 'layout'
Reset-OutputChild 'publish'
# A failed rebuild must not leave metadata referring to an older successful package.
foreach ($name in @('build-result.json', 'FluentAria.cer')) {
    $path = Join-Path $OutputDirectory $name
    if (Test-Path -LiteralPath $path -PathType Leaf) { Remove-Item -LiteralPath $path -Force }
}
$commonArgs = @(
    (Join-Path $projectDirectory 'FluentAria.App.csproj'), '/nologo', '/nr:false',
    "/p:Configuration=$Configuration", "/p:Platform=$Platform", "/p:RuntimeIdentifier=win-$architecture",
    "/p:PublishProfile=win-$Platform.pubxml", ('/p:PublishDir=' + $publish + '\'),
    '/p:GenerateAppxPackageOnBuild=false', '/p:AppxPackageSigningEnabled=false',
    '/p:SelfContained=true', '/p:PublishReadyToRun=true'
)
$restoreArguments = @('msbuild') + $commonArgs + @('/t:Restore', '/v:minimal')
$arguments = $commonArgs + @('/t:Publish', ('/bl:' + (Join-Path $OutputDirectory 'publish.binlog')), '/v:normal')
@{ executable = $MSBuildPath; arguments = $arguments; windowsSdkBin = $WindowsSdkBin } |
    ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'publish.command.json') -Encoding UTF8
Push-Location $root
try {
    & dotnet @restoreArguments *> (Join-Path $OutputDirectory 'restore.log')
    if ($LASTEXITCODE -ne 0) { throw "dotnet msbuild Restore failed ($LASTEXITCODE). See $OutputDirectory/restore.log." }
    & $MSBuildPath @arguments *> (Join-Path $OutputDirectory 'publish.log')
    if ($LASTEXITCODE -ne 0) { throw "MSBuild failed ($LASTEXITCODE). See $OutputDirectory/publish.log." }
    $recipeRoot = Join-Path $projectDirectory "bin/$Platform/$Configuration"
    $recipeFile = Get-ChildItem -LiteralPath $recipeRoot -Recurse -File -Filter 'FluentAria.build.appxrecipe' |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -First 1
    if (-not $recipeFile) { throw "FluentAria.build.appxrecipe was not generated under $recipeRoot. Enable MSIX tooling in the app project." }
    Write-Host "Merging package recipe: $($recipeFile.FullName)"
    [xml]$recipe = Get-Content -LiteralPath $recipeFile.FullName -Raw
    $namespace = New-Object System.Xml.XmlNamespaceManager($recipe.NameTable)
    $namespace.AddNamespace('m', 'http://schemas.microsoft.com/developer/msbuild/2003')
    $items = @($recipe.SelectNodes('//m:AppxPackagedFile|//m:AppXManifest', $namespace))
    if (-not $items.Count) { throw 'The appx recipe contains no packaged files or manifest.' }
    foreach ($item in $items) {
        $relative = [string]$item.PackagePath
        if (-not $relative -or [IO.Path]::IsPathRooted($relative) -or $relative -match ':' -or ($relative -split '[\\/]') -contains '..') { throw "Invalid recipe PackagePath: $relative" }
        $from = [string]$item.Include
        $published = Join-Path $publish $relative
        if (Test-Path -LiteralPath $published -PathType Leaf) { $from = $published }
        $to = Join-Path $layout $relative
        [void][IO.Directory]::CreateDirectory((Split-Path $to -Parent))
        Copy-Item -LiteralPath $from -Destination $to -Force
    }
    [xml]$manifest = Get-Content -LiteralPath (Join-Path $layout 'AppxManifest.xml') -Raw
    $identity = $manifest.Package.Identity
    if ($identity.Name -cne 'FluentAria' -or $identity.Publisher -cne 'CN=FluentAria' -or
        $identity.Version -cne $sourceIdentity.Version -or $identity.ProcessorArchitecture -cne $architecture) {
        throw 'Package layout identity differs from the source manifest or requested architecture.'
    }
    $version = [string]$identity.Version
    $msix = Join-Path $OutputDirectory "FluentAria_${version}_${Platform}.msix"
    & (Join-Path $WindowsSdkBin 'makeappx.exe') pack /d $layout /p $msix /h SHA256 /o *> (Join-Path $OutputDirectory 'makeappx.log')
    if ($LASTEXITCODE -ne 0) { throw "MakeAppx failed ($LASTEXITCODE). See $OutputDirectory/makeappx.log." }

    # Stage only the signed Framework MSIX packages explicitly declared in AppxManifest.xml.
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $manifestNs = New-Object System.Xml.XmlNamespaceManager($manifest.NameTable)
    $manifestNs.AddNamespace('f', 'http://schemas.microsoft.com/appx/manifest/foundation/windows10')
    $declaredDependencies = @($manifest.SelectNodes('/f:Package/f:Dependencies/f:PackageDependency', $manifestNs))
    if (-not $declaredDependencies.Count) { throw 'AppxManifest.xml declares no PackageDependency entries.' }

    $assets = Get-Content -LiteralPath (Join-Path $projectDirectory 'obj/project.assets.json') -Raw | ConvertFrom-Json
    $runtime = @($assets.libraries.PSObject.Properties | Where-Object { $_.Name -like 'Microsoft.WindowsAppSDK.Runtime/*' })
    if ($runtime.Count -ne 1) { throw 'Expected exactly one restored Microsoft.WindowsAppSDK.Runtime package.' }
    $runtimeDirectories = @(foreach ($folder in $assets.packageFolders.PSObject.Properties) {
        $directory = Join-Path $folder.Name $runtime[0].Value.path
        if (Test-Path -LiteralPath $directory -PathType Container) { $directory }
    })
    if ($runtimeDirectories.Count -ne 1) { throw 'Cannot uniquely locate the restored Windows App SDK Runtime redistributables.' }
    $dependencySource = Join-Path $runtimeDirectories[0] "tools/MSIX/win10-$architecture"
    $candidatePackages = @(foreach ($package in (Get-ChildItem -LiteralPath $dependencySource -File -Filter '*.msix' | Sort-Object Name)) {
        $zip = [IO.Compression.ZipFile]::OpenRead($package.FullName)
        try {
            $entry = $zip.GetEntry('AppxManifest.xml')
            if (-not $entry) { continue }
            $reader = [IO.StreamReader]::new($entry.Open())
            try { [xml]$depXml = $reader.ReadToEnd() } finally { $reader.Dispose() }
            [pscustomobject]@{
                File = $package
                Name = [string]$depXml.Package.Identity.Name
                Publisher = [string]$depXml.Package.Identity.Publisher
                Version = [version]$depXml.Package.Identity.Version
                Architecture = [string]$depXml.Package.Identity.ProcessorArchitecture
                Framework = ([string]$depXml.Package.Properties.Framework -ieq 'true')
            }
        } finally { $zip.Dispose() }
    })
    $matchedPackages = [Collections.Generic.List[IO.FileInfo]]::new()
    foreach ($declared in $declaredDependencies) {
        $reqName = $declared.GetAttribute('Name')
        $reqPublisher = $declared.GetAttribute('Publisher')
        $reqMinVersion = [version]$declared.GetAttribute('MinVersion')
        $matches = @($candidatePackages | Where-Object {
            $_.Framework -and $_.Name -ceq $reqName -and $_.Publisher -ceq $reqPublisher -and
            $_.Architecture -ieq $architecture -and $_.Version -ge $reqMinVersion
        })
        if ($matches.Count -ne 1) {
            throw "Expected exactly one Framework MSIX for declared dependency $reqName (>= $reqMinVersion, $architecture) in $dependencySource; found $($matches.Count)."
        }
        $matchedPackages.Add($matches[0].File)
    }
    Reset-OutputChild 'dependencies'
    $dependencies = @(foreach ($package in $matchedPackages | Sort-Object Name -Unique) {
        $destination = Join-Path (Join-Path $OutputDirectory 'dependencies') $package.Name
        Copy-Item -LiteralPath $package.FullName -Destination $destination -Force
        $destination
    })
    $cerPath = $null
    if ($cert) {
        & (Join-Path $WindowsSdkBin 'signtool.exe') sign /fd SHA256 /s My /sha1 $CertificateThumbprint $msix *> (Join-Path $OutputDirectory 'sign.log')
        if ($LASTEXITCODE -ne 0) { throw "SignTool failed ($LASTEXITCODE). See $OutputDirectory/sign.log." }
        $cerPath = Join-Path $OutputDirectory 'FluentAria.cer'
        Export-Certificate -Cert $cert -FilePath $cerPath -Type CERT | Out-Null
    }
    [ordered]@{
        version = $version; platform = $Platform; msix = $msix
        sha256 = (Get-FileHash -LiteralPath $msix -Algorithm SHA256).Hash.ToLowerInvariant()
        signed = [bool]$cert; cer = $cerPath; dependencies = $dependencies
    } | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath (Join-Path $OutputDirectory 'build-result.json') -Encoding UTF8
    Write-Host "Release MSIX: $msix (signed: $([bool]$cert))"
} finally { Pop-Location }

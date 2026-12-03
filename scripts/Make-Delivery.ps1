[CmdletBinding()]
param(
    [string]$OutputDirectory = 'artifacts/release',
    [string]$CertificateThumbprint
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not [IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory = Join-Path $root $OutputDirectory }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
$result = Get-Content -LiteralPath (Join-Path $OutputDirectory 'build-result.json') -Raw | ConvertFrom-Json
[xml]$manifest = Get-Content -LiteralPath (Join-Path $root 'src/FluentAria.App/Package.appxmanifest') -Raw
$version = [string]$manifest.Package.Identity.Version
$platform = [string]$result.platform
if ($version -notmatch '^\d+\.\d+\.\d+\.\d+$' -or $result.version -cne $version -or $platform -cnotin @('x64', 'ARM64')) {
    throw 'Build version/platform is invalid or does not match the source manifest.'
}
if ($manifest.Package.Identity.Name -cne 'FluentAria' -or $manifest.Package.Identity.Publisher -cne 'CN=FluentAria') { throw 'Unexpected source package identity.' }
if ($result.signed -ne $true -or -not $result.cer) { throw 'Delivery requires a signed build and public certificate. Run Build-MsixRelease.ps1 with -CertificateThumbprint.' }
function Get-Sha([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
$msixName = "FluentAria_${version}_${platform}.msix"
if ([IO.Path]::GetFileName([string]$result.msix) -cne $msixName -or (Get-Sha $result.msix) -cne $result.sha256) { throw 'Built MSIX name or SHA-256 differs from build-result.json.' }
$cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new([IO.File]::ReadAllBytes([string]$result.cer))
try {
    if ($cert.Subject -cne 'CN=FluentAria' -or (Get-Date) -lt $cert.NotBefore -or (Get-Date) -gt $cert.NotAfter) { throw 'Delivery certificate must be currently valid with subject CN=FluentAria.' }
    if ($CertificateThumbprint -and $cert.Thumbprint -cne ($CertificateThumbprint -replace '\s', '').ToUpperInvariant()) { throw 'Delivery certificate does not match -CertificateThumbprint.' }
    $CertificateThumbprint = $cert.Thumbprint
} finally { $cert.Dispose() }
$dependencySources = @($result.dependencies)
if (-not $dependencySources.Count) { throw 'Windows App SDK Runtime dependency MSIX files are missing from build-result.json.' }
$delivery = Join-Path $OutputDirectory "FluentAria-$version-$platform"
if (Test-Path -LiteralPath $delivery) {
    $items = @((Get-Item -LiteralPath $delivery)) + @(Get-ChildItem -LiteralPath $delivery -Recurse -Force)
    if (@($items | Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count) { throw "Refusing to replace delivery containing a reparse point: $delivery" }
    Remove-Item -LiteralPath $delivery -Recurse -Force
}
$payload = Join-Path $delivery 'payload'
[void][IO.Directory]::CreateDirectory($payload)
Copy-Item -LiteralPath $result.msix -Destination (Join-Path $payload $msixName)
$cerPath = Join-Path $payload 'FluentAria.cer'
Copy-Item -LiteralPath $result.cer -Destination $cerPath
$seenNames = @($msixName, 'FluentAria.cer')
$dependencies = @(foreach ($source in $dependencySources) {
    $name = [IO.Path]::GetFileName([string]$source)
    if ([IO.Path]::GetExtension($name) -ine '.msix' -or $seenNames -contains $name) { throw "Invalid or duplicate dependency file: $name" }
    $seenNames += $name
    $destination = Join-Path $payload $name
    Copy-Item -LiteralPath $source -Destination $destination
    [ordered]@{ relativePath = "payload/$name"; sha256 = Get-Sha $destination }
})
$metadata = [ordered]@{
    version = $version; platform = $platform; publisher = 'CN=FluentAria'; thumbprint = $CertificateThumbprint
    package = [ordered]@{ relativePath = "payload/$msixName"; sha256 = Get-Sha (Join-Path $payload $msixName) }
    certificate = [ordered]@{ relativePath = 'payload/FluentAria.cer'; sha256 = Get-Sha $cerPath }
    dependencies = $dependencies
}
$metadataPath = Join-Path $delivery 'release-artifacts.json'
$metadata | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $metadataPath -Encoding UTF8
$installerTemplate = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'installer/Install-FluentAria.ps1'))
if (-not $installerTemplate.Contains('__MANIFEST_SHA256__')) { throw 'Installer template is missing its manifest SHA-256 placeholder.' }
# A BOM preserves Chinese messages when the launcher uses Windows PowerShell 5.1.
[IO.File]::WriteAllText((Join-Path $delivery 'Install-FluentAria.ps1'), $installerTemplate.Replace('__MANIFEST_SHA256__', (Get-Sha $metadataPath)), [Text.UTF8Encoding]::new($true))
$launcherName = [string]::Concat([char]0x5B89, [char]0x88C5, ' FluentAria.cmd')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot "installer/$launcherName") -Destination (Join-Path $delivery $launcherName)

# Compress-Archive on Windows PowerShell may emit backslashes; write portable ZIP entries explicitly.
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$zip = "$delivery.zip"
$stream = [IO.File]::Open($zip, [IO.FileMode]::Create)
try {
    $archive = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $false, [Text.Encoding]::UTF8)
    try {
        $prefix = (Resolve-Path -LiteralPath $delivery).ProviderPath.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
        foreach ($file in Get-ChildItem -LiteralPath $delivery -Recurse -File | Sort-Object FullName) {
            $entryName = $file.FullName.Substring($prefix.Length).Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entryName, [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $archive.Dispose() }
} finally { $stream.Dispose() }
Write-Host "Delivery folder: $delivery`nDelivery ZIP: $zip"
[pscustomobject]@{ Version = $version; Platform = $platform; Directory = $delivery; Zip = $zip; Certificate = $cerPath }

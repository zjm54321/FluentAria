[CmdletBinding()]
param([switch]$Quiet)

# Only the small certificate-trust child is elevated. App installation stays with the invoking user.
$ErrorActionPreference = 'Stop'
$expectedManifestSha256 = '__MANIFEST_SHA256__'
$exitCode = 0
function Get-Sha([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Get-VerifiedPayload($Entry) {
    $relative = [string]$Entry.relativePath
    if ($relative -notmatch '^payload/[^/\\:]+\.(msix|cer)$' -or [string]$Entry.sha256 -notmatch '^[0-9a-fA-F]{64}$') { throw "发布清单包含无效文件：$relative" }
    $path = Join-Path $PSScriptRoot $relative
    if ((Get-Sha $path) -ine [string]$Entry.sha256) { throw "文件 SHA-256 校验失败，请重新下载：$relative" }
    return $path
}
function Get-PackageIdentity([string]$Path) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $entry = $archive.GetEntry('AppxManifest.xml')
        if (-not $entry) { throw "依赖包缺少 AppxManifest.xml：$Path" }
        $reader = [IO.StreamReader]::new($entry.Open())
        try { [xml]$xml = $reader.ReadToEnd() } finally { $reader.Dispose() }
        return [pscustomobject]@{
            Name = [string]$xml.Package.Identity.Name
            Publisher = [string]$xml.Package.Identity.Publisher
            Version = [version]$xml.Package.Identity.Version
            Architecture = [string]$xml.Package.Identity.ProcessorArchitecture
            Framework = ([string]$xml.Package.Properties.Framework -ieq 'true')
        }
    } finally { $archive.Dispose() }
}

try {
    Write-Host '正在校验 FluentAria 安装文件……'
    $metadataPath = Join-Path $PSScriptRoot 'release-artifacts.json'
    if ($expectedManifestSha256 -notmatch '^[0-9a-f]{64}$' -or (Get-Sha $metadataPath) -cne $expectedManifestSha256) { throw '发布清单校验失败，请使用完整解压后的官方安装包。' }
    $metadata = Get-Content -LiteralPath $metadataPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($metadata.publisher -cne 'CN=FluentAria' -or [string]$metadata.version -notmatch '^\d+\.\d+\.\d+\.\d+$' -or
        $metadata.platform -cnotin @('x64', 'ARM64') -or [string]$metadata.thumbprint -notmatch '^[0-9A-Fa-f]{40}$') { throw '发布清单中的版本、平台或发布者无效。' }
    $cerPath = Get-VerifiedPayload $metadata.certificate
    $msixPath = Get-VerifiedPayload $metadata.package
    if ([IO.Path]::GetFileName($cerPath) -cne 'FluentAria.cer' -or
        [IO.Path]::GetFileName($msixPath) -cne "FluentAria_$($metadata.version)_$($metadata.platform).msix") { throw '安装文件名与发布清单不匹配。' }
    $dependencyPaths = @(foreach ($entry in $metadata.dependencies) {
        $path = Get-VerifiedPayload $entry
        if ([IO.Path]::GetExtension($path) -ine '.msix') { throw '依赖文件必须是 MSIX 包。' }
        $path
    })
    if (-not $dependencyPaths.Count) { throw '安装包缺少 Windows App SDK Runtime 依赖。' }
    $thumbprint = ([string]$metadata.thumbprint).ToUpperInvariant()
    $cert = [Security.Cryptography.X509Certificates.X509Certificate2]::new([IO.File]::ReadAllBytes($cerPath))
    try {
        if ($cert.HasPrivateKey -or $cert.Subject -cne 'CN=FluentAria' -or $cert.Thumbprint -cne $thumbprint -or
            (Get-Date) -lt $cert.NotBefore -or (Get-Date) -gt $cert.NotAfter) { throw '公钥证书的发布者、指纹或有效期校验失败。' }
    } finally { $cert.Dispose() }
    $trustedPath = "Cert:\LocalMachine\TrustedPeople\$thumbprint"
    $trusted = Get-Item -LiteralPath $trustedPath -ErrorAction SilentlyContinue
    if ($trusted -and $trusted.Subject -cne 'CN=FluentAria') { throw '受信任证书的发布者不匹配。' }
    if (-not $trusted) {
        Write-Host '首次安装需要管理员确认，仅将已校验的 FluentAria 公钥证书加入“受信任人”。'
        # Encode data rather than interpolating a user-controlled extraction path into executable code.
        $trustData = @{ path = $cerPath; sha256 = [string]$metadata.certificate.sha256; thumbprint = $thumbprint } | ConvertTo-Json -Compress
        $trustDataBase64 = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($trustData))
        $trustScript = @'
$ErrorActionPreference = 'Stop'
try {
    $data = [Text.Encoding]::UTF8.GetString([Convert]::FromBase64String('__TRUST_DATA__')) | ConvertFrom-Json
    if ((Get-FileHash -LiteralPath $data.path -Algorithm SHA256).Hash -ine $data.sha256) { throw 'Certificate SHA-256 mismatch.' }
    $certificate = [Security.Cryptography.X509Certificates.X509Certificate2]::new([IO.File]::ReadAllBytes($data.path))
    try {
        if ($certificate.HasPrivateKey -or $certificate.Subject -cne 'CN=FluentAria' -or $certificate.Thumbprint -cne $data.thumbprint) { throw 'Unexpected public certificate.' }
        $store = [Security.Cryptography.X509Certificates.X509Store]::new('TrustedPeople', 'LocalMachine')
        $store.Open([Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        try { $store.Add($certificate) } finally { $store.Close() }
    } finally { $certificate.Dispose() }
    exit 0
} catch { Write-Error -ErrorRecord $_ -ErrorAction Continue; exit 1 }
'@
        $encoded = [Convert]::ToBase64String([Text.Encoding]::Unicode.GetBytes($trustScript.Replace('__TRUST_DATA__', $trustDataBase64)))
        $powershell = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
        $child = Start-Process -FilePath $powershell -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-EncodedCommand', $encoded) -Verb RunAs -Wait -PassThru
        if ($child.ExitCode -ne 0) { throw "证书信任设置失败（退出码 $($child.ExitCode)）。" }
        $trusted = Get-Item -LiteralPath $trustedPath
        if ($trusted.Subject -cne 'CN=FluentAria') { throw '证书信任设置后的发布者校验失败。' }
    }

    Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
    $dependencies = @(foreach ($path in $dependencyPaths) { [pscustomobject]@{ Path = $path; Identity = Get-PackageIdentity $path } })
    foreach ($dependency in $dependencies | Sort-Object @{ Expression = { $_.Identity.Framework }; Descending = $true }) {
        $identity = $dependency.Identity
        $installed = @(Get-AppxPackage -Name $identity.Name | Where-Object {
            $_.Name -ceq $identity.Name -and $_.Publisher -ceq $identity.Publisher -and
            [version]$_.Version -ge $identity.Version -and [string]$_.Architecture -ieq $identity.Architecture
        })
        if ($installed.Count) { Write-Host "依赖已安装：$($identity.Name)"; continue }
        Write-Host "正在安装依赖：$($identity.Name)"
        $arguments = @{ Path = $dependency.Path; ForceApplicationShutdown = $true }
        $otherDependencies = @($dependencyPaths | Where-Object { $_ -cne $dependency.Path })
        if ($otherDependencies.Count) { $arguments.DependencyPath = $otherDependencies }
        Add-AppxPackage @arguments
    }
    Write-Host "正在为当前用户安装 FluentAria v$($metadata.version)……"
    Add-AppxPackage -Path $msixPath -DependencyPath $dependencyPaths -ForceApplicationShutdown
    Write-Host "FluentAria v$($metadata.version) 安装完成，可在开始菜单启动或右键卸载" -ForegroundColor Green
} catch {
    $exitCode = 1
    Write-Host "安装失败：$($_.Exception.Message)" -ForegroundColor Red
} finally {
    if (-not $Quiet) { [void](Read-Host '按 Enter 键关闭窗口') }
}
exit $exitCode

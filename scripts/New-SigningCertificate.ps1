[CmdletBinding()]
param(
    [string]$OutputDirectory = 'artifacts/cert',
    [string]$Password
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
if (-not [IO.Path]::IsPathRooted($OutputDirectory)) { $OutputDirectory = Join-Path $root $OutputDirectory }
$OutputDirectory = [IO.Path]::GetFullPath($OutputDirectory)
[void][IO.Directory]::CreateDirectory($OutputDirectory)

if (-not $PSBoundParameters.ContainsKey('Password')) {
    $bytes = New-Object byte[] 24
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    try { $random.GetBytes($bytes) } finally { $random.Dispose() }
    $Password = [Convert]::ToBase64String($bytes).Replace('+', '-').Replace('/', '_')
}
if ([string]::IsNullOrEmpty($Password)) { throw 'The PFX password must not be empty.' }
$securePassword = ConvertTo-SecureString -String $Password -AsPlainText -Force
$cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject 'CN=FluentAria' -FriendlyName 'FluentAria Code Signing' `
    -CertStoreLocation 'Cert:\CurrentUser\My' -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 3072 `
    -HashAlgorithm SHA256 -NotAfter (Get-Date).AddYears(10)
$pfxPath = Join-Path $OutputDirectory 'FluentAria.pfx'
$cerPath = Join-Path $OutputDirectory 'FluentAria.cer'
$base64Path = Join-Path $OutputDirectory 'FluentAria.pfx.base64.txt'
$infoPath = Join-Path $OutputDirectory 'cert-info.json'
Export-PfxCertificate -Cert $cert -FilePath $pfxPath -Password $securePassword | Out-Null
Export-Certificate -Cert $cert -FilePath $cerPath -Type CERT | Out-Null
[IO.File]::WriteAllText($base64Path, [Convert]::ToBase64String([IO.File]::ReadAllBytes($pfxPath)), [Text.UTF8Encoding]::new($false))
$info = [ordered]@{
    subject = $cert.Subject
    thumbprint = $cert.Thumbprint
    notBeforeUtc = $cert.NotBefore.ToUniversalTime().ToString('o')
    notAfterUtc = $cert.NotAfter.ToUniversalTime().ToString('o')
    pfxPath = $pfxPath
    cerPath = $cerPath
    base64Path = $base64Path
}
$info | ConvertTo-Json | Set-Content -LiteralPath $infoPath -Encoding UTF8
Write-Host "Signing certificate: $($cert.Thumbprint) ($($cert.Subject))"
Write-Host "PFX: $pfxPath`nCER: $cerPath`nBase64: $base64Path`nMetadata: $infoPath"
Write-Host 'Keep the PFX, Base64 file, and password private. The returned Password is a SecureString; capture the result to retain a generated password.'
[pscustomobject]@{ Thumbprint = $cert.Thumbprint; PfxPath = $pfxPath; CerPath = $cerPath; Base64Path = $base64Path; InfoPath = $infoPath; Password = $securePassword }

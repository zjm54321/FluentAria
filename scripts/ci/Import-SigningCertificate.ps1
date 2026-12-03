[CmdletBinding()]
param([switch]$AllowEphemeral)

# Inputs: SIGNING_PFX_BASE64, SIGNING_PFX_PASSWORD, SIGNING_CERT_THUMBPRINT.
# GITHUB_OUTPUT: thumbprint, ephemeral. Private keys remain in CurrentUser\My only.
$ErrorActionPreference = 'Stop'
$subject = 'CN=FluentAria'
function Set-StepOutput([string]$Name, [string]$Value) {
    if ($env:GITHUB_OUTPUT) { Add-Content -LiteralPath $env:GITHUB_OUTPUT -Value "$Name=$Value" -Encoding UTF8 }
    Write-Host "$Name=$Value"
}
function Assert-SigningCertificate($Certificate, [string]$ExpectedThumbprint) {
    if (-not $Certificate -or -not $Certificate.HasPrivateKey) { throw 'The signing certificate must contain a private key.' }
    if ($Certificate.Thumbprint.ToUpperInvariant() -cne $ExpectedThumbprint) { throw 'Imported certificate thumbprint does not match SIGNING_CERT_THUMBPRINT.' }
    if ($Certificate.Subject -cne $subject) { throw "Signing certificate subject must be $subject (got $($Certificate.Subject))." }
    if ((Get-Date) -lt $Certificate.NotBefore -or (Get-Date) -gt $Certificate.NotAfter) { throw 'Signing certificate is not currently valid.' }
}

$hasPfx = -not [string]::IsNullOrWhiteSpace($env:SIGNING_PFX_BASE64)
$hasPassword = -not [string]::IsNullOrWhiteSpace($env:SIGNING_PFX_PASSWORD)
$hasThumbprint = -not [string]::IsNullOrWhiteSpace($env:SIGNING_CERT_THUMBPRINT)
if (-not $hasPfx) {
    if ($hasPassword -or $hasThumbprint) { throw 'Signing secrets are incomplete: SIGNING_PFX_BASE64 is missing.' }
    if (-not $AllowEphemeral) { throw 'SIGNING_PFX_BASE64 is not set; publishing requires all three signing secrets.' }
    Write-Warning 'Signing secrets are unavailable; creating a seven-day CN=FluentAria certificate for CI validation only, not distribution.'
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $subject -FriendlyName 'FluentAria Ephemeral CI Signing' `
        -CertStoreLocation 'Cert:\CurrentUser\My' -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 3072 `
        -HashAlgorithm SHA256 -NotAfter (Get-Date).AddDays(7)
    Assert-SigningCertificate $cert $cert.Thumbprint.ToUpperInvariant()
    Set-StepOutput 'thumbprint' $cert.Thumbprint
    Set-StepOutput 'ephemeral' 'true'
    return
}
if (-not $hasPassword -or -not $hasThumbprint) { throw 'SIGNING_PFX_PASSWORD and SIGNING_CERT_THUMBPRINT are required with SIGNING_PFX_BASE64.' }
$expected = ($env:SIGNING_CERT_THUMBPRINT -replace '\s', '').ToUpperInvariant()
if ($expected -notmatch '^[0-9A-F]{40}$') { throw 'SIGNING_CERT_THUMBPRINT must be a SHA-1 certificate thumbprint.' }
$temporaryDirectory = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
$pfx = Join-Path $temporaryDirectory ('fluentaria-signing-' + [guid]::NewGuid().ToString('N') + '.pfx')
try {
    [IO.File]::WriteAllBytes($pfx, [Convert]::FromBase64String(($env:SIGNING_PFX_BASE64 -replace '\s', '')))
    $password = ConvertTo-SecureString -String $env:SIGNING_PFX_PASSWORD -AsPlainText -Force
    $imported = @(Import-PfxCertificate -FilePath $pfx -CertStoreLocation 'Cert:\CurrentUser\My' -Password $password)
    $certificates = @($imported | Where-Object { $_.HasPrivateKey -and $_.Thumbprint.ToUpperInvariant() -ceq $expected })
    if ($certificates.Count -ne 1) { throw 'The PFX must contain exactly one private-key certificate matching SIGNING_CERT_THUMBPRINT.' }
    $cert = $certificates[0]
    Assert-SigningCertificate $cert $expected
    Set-StepOutput 'thumbprint' $cert.Thumbprint
    Set-StepOutput 'ephemeral' 'false'
} finally {
    if (Test-Path -LiteralPath $pfx) { Remove-Item -LiteralPath $pfx -Force }
}

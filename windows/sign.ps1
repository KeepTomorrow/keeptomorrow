# Authenticode for release files. The thumbprint comes from the owner's certificate.
param(
    [Parameter(Mandatory)][string]$Path,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string]$Thumbprint,
    [switch]$VerifyOnly
)
$ErrorActionPreference = 'Stop'
$file = (Get-Item -LiteralPath $Path).FullName
$sdk = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
$tool = Get-ChildItem -LiteralPath $sdk -Directory -ErrorAction SilentlyContinue |
    Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
    Sort-Object { [version]$_.Name } -Descending |
    ForEach-Object { Join-Path $_.FullName 'x64\signtool.exe' } |
    Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (-not $tool) { $tool = (Get-Command signtool.exe -CommandType Application -ErrorAction SilentlyContinue).Source }
if (-not $tool) { throw 'Install Windows SDK Signing Tools for Desktop Apps.' }

if (-not $VerifyOnly) {
    $store = 'CurrentUser'
    if (-not (Test-Path "Cert:\$store\My\$Thumbprint")) { $store = 'LocalMachine' }
    $cert = Get-Item "Cert:\$store\My\$Thumbprint" -ErrorAction SilentlyContinue
    if (-not $cert -or -not $cert.HasPrivateKey -or $cert.Subject -eq $cert.Issuer) {
        throw 'Connect the selected code-signing certificate or sign in to SimplySign Desktop.'
    }
    $options = @('/s', 'My', '/sha1', $Thumbprint)
    if ($store -eq 'LocalMachine') { $options += '/sm' }
    & $tool sign @options /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $file
    if ($LASTEXITCODE -ne 0) { throw "Signing failed for $file." }
}

$signature = Get-AuthenticodeSignature -LiteralPath $file
if ($signature.SignatureType -ne 'Authenticode' -or $signature.Status -ne 'Valid' -or
    $signature.SignerCertificate.Thumbprint -ne $Thumbprint -or
    $signature.SignerCertificate.Subject -eq $signature.SignerCertificate.Issuer -or
    -not $signature.TimeStamperCertificate) {
    throw "$file needs a trusted, timestamped signature from the selected release certificate."
}
$verified = & $tool verify /pa /all /tw $file
if ($LASTEXITCODE -ne 0) { throw "Authenticode verification failed for $file." }
if (-not ($verified -match '^\s*0\s+sha256\s+RFC3161\s*$')) {
    throw "$file needs a SHA-256 signature with an RFC 3161 timestamp."
}

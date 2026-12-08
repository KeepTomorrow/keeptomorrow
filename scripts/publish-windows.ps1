# Stages the release EXE and its Ed25519-signed manifest. Upload the manifest last.
# See windows/SIGNING.md. Sandbox updates use -Test and their own key.
param(
    [Parameter(Mandatory)][string]$Setup,
    [ValidatePattern('^[0-9a-fA-F]{40}$')][string]$SignerThumbprint,
    [string]$Key,
    [string]$Out,
    [switch]$PhoneSetup,
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
function Refuse($why) { throw "Not published: $why" }

if ($Test -and ($PhoneSetup -or $SignerThumbprint)) { Refuse '-Test is only for unsigned debug installer updates.' }
if (-not $Test -and -not $SignerThumbprint) { Refuse 'supply the approved release certificate with -SignerThumbprint.' }
if (-not (Test-Path -LiteralPath $Setup -PathType Leaf)) { Refuse "$Setup is missing." }
$source = Get-Item -LiteralPath $Setup
$stage = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ("KeepTomorrow-" + [guid]::NewGuid()))).FullName
try {
    $exe = Join-Path $stage 'payload.exe'
    Copy-Item -LiteralPath $source.FullName -Destination $exe
    $info = (Get-Item -LiteralPath $exe).VersionInfo
    $product = "$($info.ProductName)".Trim()
    $built = "$($info.ProductVersion)".Trim()
    if ($PhoneSetup) {
        if ($source.Name -ne 'KeepTomorrow-Phone-Setup.exe' -or $product -ne 'KeepTomorrow Phone Setup' -or
            $built -notmatch '^\d+\.\d+\.\d+$') { Refuse 'expected a versioned KeepTomorrow Phone Setup build.' }
        $version = $built
        $file = "KeepTomorrow-Phone-Setup-$version.exe"
        $header = 'keeptomorrow-phone-setup 1'
        $channel = 'phone-setup'
    } else {
        if ($product -ne 'KeepTomorrow' -or $source.Name -notmatch '^KeepTomorrow-(\d+\.\d+\.\d+)-setup\.exe$') {
            Refuse 'expected a KeepTomorrow installer with its version in its name.'
        }
        $version = $Matches[1]
        $wanted = if ($Test) { "$version debug" } else { $version }
        if ($built -ne $wanted) { Refuse "this installer is '$built' inside, not '$wanted'." }
        $file = $source.Name
        $header = 'keeptomorrow-windows 1'
        $channel = 'windows'
    }
    if (-not $Out) {
        if ($Test) { $channel = 'sandbox\windows' }
        $Out = "$PSScriptRoot\..\dist\$channel\v1"
    }
    if (-not $Test) {
        & "$PSScriptRoot\..\windows\sign.ps1" -Path $exe -Thumbprint $SignerThumbprint -VerifyOnly
    } else {
        # A public test seed. Release builds only trust the production update key.
        $seed = [Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::ASCII.GetBytes('KeepTomorrow sandbox test key'))
        $der = [byte[]]((0x30,0x2e,0x02,0x01,0x00,0x30,0x05,0x06,0x03,0x2b,0x65,0x70,0x04,0x22,0x04,0x20) + $seed)
        $Key = Join-Path $stage 'test-key.pem'
        [IO.File]::WriteAllText($Key, "-----BEGIN PRIVATE KEY-----`n$([Convert]::ToBase64String($der))`n-----END PRIVATE KEY-----`n")
    }
    if (-not $Key) { $Key = Join-Path $PSScriptRoot '..\..\keeptomorrow-signing\windows-ed25519.pem' }
    if (-not (Test-Path -LiteralPath $Key -PathType Leaf)) { Refuse 'the Windows update signing key is missing.' }
    $openssl = (Get-Command openssl.exe -CommandType Application -ErrorAction SilentlyContinue).Source
    if (-not $openssl) { $openssl = "$env:ProgramFiles\Git\usr\bin\openssl.exe" }
    if (-not (Test-Path -LiteralPath $openssl)) { Refuse 'install OpenSSL 3 or Git for Windows.' }
    $size = (Get-Item -LiteralPath $exe).Length
    $sha256 = (Get-FileHash -LiteralPath $exe -Algorithm SHA256).Hash.ToLowerInvariant()
    [IO.File]::WriteAllText("$stage\manifest", "$header`nversion $version`nfile $file`nsize $size`nsha256 $sha256`n")
    & $openssl pkeyutl -sign -inkey $Key -rawin -in "$stage\manifest" -out "$stage\manifest.sig"
    if ($LASTEXITCODE) { Refuse 'OpenSSL could not sign the manifest.' }
    if (-not $Test) {
        # The public key trusted by released Windows installations.
        [IO.File]::WriteAllText("$stage\public.pem", "-----BEGIN PUBLIC KEY-----`nMCowBQYDK2VwAyEAhnFq7pjrQb3sBKY7BGDiyuBvnoSl8QtF/kgfj5zI/Hc=`n-----END PUBLIC KEY-----`n")
        & $openssl pkeyutl -verify -pubin -inkey "$stage\public.pem" -rawin -in "$stage\manifest" -sigfile "$stage\manifest.sig"
        if ($LASTEXITCODE) { Refuse 'the key does not match the released Windows update key.' }
    }
    $output = [IO.Directory]::CreateDirectory($Out).FullName
    $lock = [IO.FileStream]::new((Join-Path $output '.publishing'), 'OpenOrCreate', 'ReadWrite', 'None', 1, 'DeleteOnClose')
    try {
        [IO.File]::Copy($exe, (Join-Path $output $file), $true)
        foreach ($name in 'manifest.sig', 'manifest') {
            [IO.File]::Copy((Join-Path $stage $name), (Join-Path $output $name), $true)
        }
    } finally { $lock.Dispose() }
    "Staged $version in $output"
} finally {
    # This directory contains only this invocation's files.
    foreach ($item in (Get-ChildItem -LiteralPath $stage -File)) { [IO.File]::Delete($item.FullName) }
    [IO.Directory]::Delete($stage)
}

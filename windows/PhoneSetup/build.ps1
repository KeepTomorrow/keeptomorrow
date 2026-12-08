# Builds one portable Windows x64 executable with the .NET runtime and the app's fonts.
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.0.0',
    [ValidatePattern('^[0-9a-fA-F]{40}$')][string]$SignerThumbprint
)
$ErrorActionPreference = 'Stop'
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1)
if (-not $dotnet) { $dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" }
if (-not (Test-Path $dotnet)) { throw 'Install the .NET 10 SDK first.' }
$out = Join-Path $PSScriptRoot 'bin\portable'
$publishArgs = @("$PSScriptRoot\PhoneSetup.csproj", '-c', 'Release', '-r', 'win-x64', '--self-contained', '-o', $out,
    '-p:PublishSingleFile=true', '-p:IncludeAllContentForSelfExtract=true', '-p:EnableCompressionInSingleFile=true',
    "-p:Version=$Version")
if ($SignerThumbprint) { $publishArgs += "-p:SignerThumbprint=$SignerThumbprint" }
& $dotnet publish @publishArgs
if ($LASTEXITCODE) { throw 'Building Phone Setup failed.' }
$exe = Join-Path $out 'KeepTomorrow-Phone-Setup.exe'
if ($SignerThumbprint) {
    $signed = [IO.Directory]::CreateDirectory("$PSScriptRoot\bin\signed").FullName
    $candidate = Join-Path $signed ("$([guid]::NewGuid()).exe")
    try {
        Copy-Item -LiteralPath $exe -Destination $candidate
        & "$PSScriptRoot\..\sign.ps1" -Path $candidate -Thumbprint $SignerThumbprint
        $exe = Join-Path $signed 'KeepTomorrow-Phone-Setup.exe'
        Move-Item -LiteralPath $candidate -Destination $exe -Force
    } finally { [IO.File]::Delete($candidate) }
}
Write-Output $exe

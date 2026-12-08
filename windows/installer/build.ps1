# Builds the Windows installer. Publishes the service and the app (self-contained, x64) into
# bin\publish, then compiles KeepTomorrow.iss with Inno Setup 6 if it's installed. From the repo:
#   powershell -ExecutionPolicy Bypass -File windows\installer\build.ps1 [-Version 1.0.0] [-Configuration Debug]
# A debug build talks to a server on the PC itself and trusts the sandbox test's update key, so it's only for the sandbox.
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version = '1.0.0',
    [ValidateSet('Release', 'Debug')][string]$Configuration = 'Release',
    [ValidatePattern('^[0-9a-fA-F]{40}$')][string]$SignerThumbprint
)
$ErrorActionPreference = 'Stop'
if ($SignerThumbprint -and $Configuration -eq 'Debug') { throw 'Only release builds can be signed.' }
$dotnet = (Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -First 1)
if (-not $dotnet) { $dotnet = "$env:LOCALAPPDATA\Microsoft\dotnet\dotnet.exe" }
if (-not (Test-Path $dotnet)) { throw 'Install the .NET 10 SDK first.' }
$publish = "$PSScriptRoot\bin\publish"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

foreach ($project in 'Service\Service.csproj', 'App\App.csproj') {
    & $dotnet publish "$PSScriptRoot\..\$project" -c $Configuration -r win-x64 --self-contained -p:DebugType=none "-p:Version=$Version" -o $publish
    if ($LASTEXITCODE) { throw "Publishing $project failed." }
}

# Without its lists the service blocks nothing, and a category without its list does nothing.
# Our own lists aren't public, so a build from a public clone needs only HaGeZi's.
$lists = @('blocklist\hagezi-gambling.txt')
if (Test-Path "$PSScriptRoot\..\..\lists\private") {
    $lists += 'blocklist\own-gambling.*', 'categories\crypto.*', 'categories\trading.*', 'categories\skins.*'
} else {
    Write-Host 'No lists\private: building without our own lists, so the app offers no extra categories.'
}
foreach ($list in $lists) {
    if (-not (Test-Path "$publish\lists\$list")) { throw "lists\$list is missing. Run scripts/update-lists.sh first." }
}

$iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    if ($SignerThumbprint) { throw 'Install Inno Setup 6 to build the signed installer.' }
    Write-Host "Published to $publish. Install Inno Setup 6 to build the installer from it."
    return
}
$defines = @("/DAppVersion=$Version")
if ($Configuration -eq 'Debug') { $defines += '/DDebug' }
if ($SignerThumbprint) {
    $sign = (Resolve-Path "$PSScriptRoot\..\sign.ps1").Path
    foreach ($name in 'KeepTomorrow.exe', 'KeepTomorrow.Service.exe', 'KeepTomorrow.dll', 'KeepTomorrow.Service.dll', 'KeepTomorrow.Filter.dll', 'KeepTomorrow.Lock.dll') {
        & $sign -Path (Join-Path $publish $name) -Thumbprint $SignerThumbprint
    }
    $shell = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
    $defines += '/DSignRelease', "/O$PSScriptRoot\bin\signed"
    $defines += '/Skt=$q{0}$q -NoProfile -ExecutionPolicy Bypass -File $q{1}$q -Thumbprint {2} -Path $f' -f $shell, $sign.Replace('$','$$'), $SignerThumbprint
}
& $iscc @defines "$PSScriptRoot\KeepTomorrow.iss"
if ($LASTEXITCODE) { throw 'Inno Setup failed.' }

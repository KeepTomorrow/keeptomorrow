# Builds the Windows installer. Publishes the service and the app (self-contained, x64) into
# bin\publish, then compiles KeepTomorrow.iss with Inno Setup 6 if it's installed. From the repo:
#   powershell -ExecutionPolicy Bypass -File windows\installer\build.ps1 [-Version 1.0.0]
param([string]$Version = '1.0.0')
$ErrorActionPreference = 'Stop'
$publish = "$PSScriptRoot\bin\publish"
if (Test-Path $publish) { Remove-Item $publish -Recurse -Force }

foreach ($project in 'Service\Service.csproj', 'App\App.csproj') {
    dotnet publish "$PSScriptRoot\..\$project" -c Release -r win-x64 --self-contained -p:DebugType=none "-p:Version=$Version" -o $publish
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
    Write-Host "Published to $publish. Install Inno Setup 6 to build the installer from it."
    return
}
& $iscc "/DAppVersion=$Version" "$PSScriptRoot\KeepTomorrow.iss"
if ($LASTEXITCODE) { throw 'Inno Setup failed.' }

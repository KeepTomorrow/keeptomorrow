# Tests the Windows service in Windows Sandbox, never on this PC. Run from the repo:
#   powershell -ExecutionPolicy Bypass -File windows\sandbox\run.ps1 [-Installer | -PhoneSetup]
# It publishes a debug build of the service (which also blocks example.org) and the app, starts a
# sandbox that runs inside.ps1, waits for the result and prints it. The sandbox shuts itself down.
# -Installer builds three debug versions of the installer instead and runs installer.ps1. 0.0.2 and 0.0.3,
# which is broken, are also published as updates, signed with the test key that debug builds trust.
# -PhoneSetup opens the portable phone setup wizard in an offline sandbox.
# -ReleaseInstaller <exe> -ReleaseHelper <exe> tests the two exact release files together, offline.
[CmdletBinding(DefaultParameterSetName = 'Service')]
param(
    [Parameter(ParameterSetName = 'Installer', Mandatory)][switch]$Installer,
    [Parameter(ParameterSetName = 'PhoneSetup', Mandatory)][switch]$PhoneSetup,
    [Parameter(ParameterSetName = 'Release', Mandatory)][string]$ReleaseInstaller,
    [Parameter(ParameterSetName = 'Release', Mandatory)][string]$ReleaseHelper
)
$ErrorActionPreference = 'Stop'
$work = Join-Path $env:TEMP 'keeptomorrow-sandbox'
$app = Join-Path $work 'app'
$out = Join-Path $work 'out'
if (Get-Command wsb -ErrorAction SilentlyContinue) {
    $sessions = wsb list --raw | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $null -eq $sessions.WindowsSandboxEnvironments) { throw 'Could not check running Sandboxes.' }
    if ($sessions.WindowsSandboxEnvironments.Count) { throw 'Close the existing Windows Sandbox before starting another run.' }
}
if ($ReleaseInstaller) {
    $setupFile = Get-Item -LiteralPath $ReleaseInstaller
    $helperFile = Get-Item -LiteralPath $ReleaseHelper
    foreach ($file in $setupFile, $helperFile) {
        if ($file.PSIsContainer -or $file.FullName.StartsWith("$work\", [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Select release executables outside the temporary sandbox workspace.'
        }
    }
}
if (Test-Path -LiteralPath $work) {
    $previous = Get-Item -LiteralPath $work
    if ($previous.FullName -ne [IO.Path]::GetFullPath($work) -or ($previous.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw 'Unexpected sandbox workspace.'
    }
    Remove-Item -LiteralPath $previous.FullName -Recurse -Force
}
New-Item -ItemType Directory $app, $out | Out-Null

if ($ReleaseInstaller) {
    Copy-Item -LiteralPath $setupFile.FullName -Destination "$app\release-setup.exe"
    Copy-Item -LiteralPath $helperFile.FullName -Destination "$app\KeepTomorrow-Phone-Setup.exe"
    $test = 'release.ps1'
} elseif ($PhoneSetup) {
    & "$PSScriptRoot\..\PhoneSetup\build.ps1"
    Copy-Item "$PSScriptRoot\..\PhoneSetup\bin\portable\KeepTomorrow-Phone-Setup.exe" $app
    $test = 'phone-setup.ps1'
} elseif ($Installer) {
    $setup = "$PSScriptRoot\..\installer"
    foreach ($version in '0.0.1', '0.0.2') {
        & "$setup\build.ps1" -Version $version -Configuration Debug | Out-Null
        Move-Item "$setup\bin\KeepTomorrow-$version-setup.exe" $app
    }
    # 0.0.3's filter is broken, so its service can't start (though "install" runs) and updating to it has to roll back.
    Set-Content "$setup\bin\publish\KeepTomorrow.Filter.dll" 'broken'
    $iscc = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    & $iscc /DAppVersion=0.0.3 /DDebug "$setup\KeepTomorrow.iss" | Out-Null
    Move-Item "$setup\bin\KeepTomorrow-0.0.3-setup.exe" $app
    Remove-Item "$setup\bin\publish" -Recurse # So the broken build is never packed again.
    foreach ($version in '0.0.2', '0.0.3') {
        & "$PSScriptRoot\..\..\scripts\publish-windows.ps1" "$app\KeepTomorrow-$version-setup.exe" -Test -Out "$app\update-$version\windows\v1" | Out-Null
    }
    $test = 'installer.ps1'
} else {
    foreach ($project in 'Service\Service.csproj', 'App\App.csproj') {
        dotnet publish "$PSScriptRoot\..\$project" -c Debug -r win-x64 --self-contained -o $app | Out-Null
        if ($LASTEXITCODE) { throw "Building $project failed." }
    }
    $test = 'inside.ps1'
}

@"
<Configuration>
  $(if ($PhoneSetup -or $ReleaseInstaller) { '<Networking>Disable</Networking>' })
  <MappedFolders>
    <MappedFolder><HostFolder>$app</HostFolder><SandboxFolder>C:\kt\app</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$PSScriptRoot</HostFolder><SandboxFolder>C:\kt\sandbox</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$out</HostFolder><SandboxFolder>C:\out</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -ExecutionPolicy Bypass -File C:\kt\sandbox\$test</Command></LogonCommand>
</Configuration>
"@ | Out-File "$work\test.wsb" -Encoding utf8
Start-Process "$work\test.wsb"

$minutes = switch ($PSCmdlet.ParameterSetName) {
    'PhoneSetup' { 5 }
    'Release' { 20 }
    'Installer' { 30 }
    default { 40 } # Includes browser checks and the safety net's ten-minute wait.
}
$deadline = (Get-Date).AddMinutes($minutes)
while (-not (Test-Path "$out\done") -and (Get-Date) -lt $deadline) { Start-Sleep 5 }
if (-not (Test-Path "$out\done")) { throw "Sandbox test timed out. Logs: $out" }
if ($ReleaseInstaller -and (Test-Path "$out\release.txt")) { Get-Content "$out\release.txt" }
Get-Content "$out\result.txt"
"Screenshots and logs: $out"
if (Test-Path "$out\failed") { throw "Sandbox test failed. Logs: $out" }

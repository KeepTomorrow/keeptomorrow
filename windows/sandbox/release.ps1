# Tests the actual installer and phone helper in an offline Sandbox.
$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or -not (Test-Path C:\out -PathType Container)) {
    throw 'Use windows\sandbox\run.ps1 with -ReleaseInstaller and -ReleaseHelper.'
}
. "$PSScriptRoot\ask.ps1"

try {
    $setup = Get-Item C:\kt\app\release-setup.exe
    $helper = Get-Item C:\kt\app\KeepTomorrow-Phone-Setup.exe
    $version = $setup.VersionInfo.ProductVersion.Trim()
    if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a Release installer.' }
    foreach ($file in $setup, $helper) {
        "$($file.Name) SHA-256 $((Get-FileHash $file.FullName).Hash)" | Add-Content C:\out\release.txt
    }

    $argsSilent = '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART'
    $install = Start-Process $setup.FullName "$argsSilent /LOG=C:\out\release-install.log" -Wait -PassThru
    if ($install.ExitCode -ne 0) { throw "Setup exited with $($install.ExitCode)." }
    $entry = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{2B74B892-34B5-41DB-99FB-BB2C3AA5BB99}_is1'
    $registration = Get-ItemProperty $entry
    if ($registration.DisplayVersion -ne $version) { throw 'The installed version differs from the installer.' }
    $service = Get-Service KeepTomorrow
    $status = Ask @{ command = 'Status' } | ConvertFrom-Json
    if ($service.Status -ne 'Running' -or -not $status.ok -or $status.status.locked -ne $false) {
        throw 'The installed service did not report a fresh, unlocked device.'
    }
    $menu = Join-Path ([Environment]::GetFolderPath('CommonPrograms')) 'KeepTomorrow.lnk'
    $target = (New-Object -ComObject WScript.Shell).CreateShortcut($menu).TargetPath
    if ($target -ne "$env:ProgramFiles\KeepTomorrow\KeepTomorrow.exe") { throw 'Invalid Start menu shortcut.' }
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
    $ui = Start-Process $target -PassThru
    $heading = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, 'What it blocks')
    $until = (Get-Date).AddSeconds(90)
    do {
        Start-Sleep -Milliseconds 300
        $ui.Refresh()
        if ($ui.HasExited) { throw "The installed app exited during startup ($($ui.ExitCode))." }
        if ($ui.MainWindowHandle -ne [IntPtr]::Zero) {
            $window = [Windows.Automation.AutomationElement]::FromHandle($ui.MainWindowHandle)
            $welcome = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $heading)
        }
    } until ($welcome -or (Get-Date) -ge $until)
    if (-not $welcome) { throw "The welcome page did not appear (window '$($ui.MainWindowTitle)')." }
    if (-not $ui.CloseMainWindow() -or -not $ui.WaitForExit(10000)) { throw 'The installed app did not close.' }

    $uninstaller = $registration.UninstallString.Trim('"')
    $uninstall = Start-Process $uninstaller "$argsSilent /LOG=C:\out\release-uninstall.log" -Wait -PassThru
    if ($uninstall.ExitCode -ne 0 -or (Test-Path $entry) -or (Test-Path $target) -or
        (Get-Service KeepTomorrow -ErrorAction SilentlyContinue) -or (Test-Path $menu)) {
        throw 'Uninstall failed to remove the application, service, or Start menu entry.'
    }
    "PASS: Release $version installed offline. Service status, Start menu app and uninstall verified." | Add-Content C:\out\release.txt
} catch {
    "FAIL: $_" | Set-Content C:\out\result.txt
    Get-WinEvent -FilterHashtable @{ LogName = 'Application'; Level = 2; StartTime = (Get-Date).AddMinutes(-10) } -ErrorAction SilentlyContinue |
        Select-Object -First 8 TimeCreated, ProviderName, Message | Format-List | Out-File C:\out\release-errors.txt
    New-Item C:\out\failed, C:\out\done -ItemType File | Out-Null
    shutdown /s /t 3
    return
}
& "$PSScriptRoot\phone-setup.ps1"

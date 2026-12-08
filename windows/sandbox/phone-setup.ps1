# The portable wizard's first step, in an offline Windows Sandbox with no phone.
$ErrorActionPreference = 'Stop'
if ($env:USERNAME -ne 'WDAGUtilityAccount' -or -not (Test-Path C:\out -PathType Container)) {
    throw 'Run this with windows\sandbox\run.ps1 -PhoneSetup.'
}

function Control($name) {
    $condition = [Windows.Automation.PropertyCondition]::new([Windows.Automation.AutomationElement]::NameProperty, $name)
    $deadline = (Get-Date).AddSeconds(10)
    do {
        $element = $window.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
        if ($element) { return $element }
        Start-Sleep -Milliseconds 100
    } while ((Get-Date) -lt $deadline)
    throw "Missing wizard control: $name"
}

function Screenshot {
    # Render the window directly; an offline Sandbox can have no active desktop display.
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class WindowCapture {
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr window, out Rect bounds);
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr target, uint flags);
}
'@
    $handle = $wizard.MainWindowHandle
    $bounds = New-Object WindowCapture+Rect
    if (-not [WindowCapture]::GetClientRect($handle, [ref]$bounds) -or $bounds.Right -lt 200 -or $bounds.Bottom -lt 200) {
        return 'The Sandbox had no drawable window for a screenshot.'
    }
    $shot = [Drawing.Bitmap]::new($bounds.Right, $bounds.Bottom)
    $graphics = [Drawing.Graphics]::FromImage($shot)
    try {
        $dc = $graphics.GetHdc()
        try {
            if (-not [WindowCapture]::PrintWindow($handle, $dc, 3)) { return 'Windows could not render a screenshot.' }
        } finally { $graphics.ReleaseHdc($dc) }
        $shot.Save('C:\out\phone-setup-welcome.png', [Drawing.Imaging.ImageFormat]::Png)
        return 'See phone-setup-welcome.png.'
    } finally { $graphics.Dispose(); $shot.Dispose() }
}

try {
    Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing
    $wizard = Start-Process C:\kt\app\KeepTomorrow-Phone-Setup.exe -PassThru
    $deadline = (Get-Date).AddSeconds(60)
    do {
        Start-Sleep -Milliseconds 250
        $wizard.Refresh()
        if ($wizard.HasExited) { throw "Wizard exited during startup: $($wizard.ExitCode)" }
    } until ($wizard.MainWindowTitle -eq 'KeepTomorrow Phone Setup' -or (Get-Date) -ge $deadline)
    if ($wizard.MainWindowTitle -ne 'KeepTomorrow Phone Setup') { throw 'Wizard window did not appear.' }
    if (-not $wizard.WaitForInputIdle(15000)) { throw 'Wizard did not finish drawing its welcome page.' }
    $window = [Windows.Automation.AutomationElement]::FromHandle($wizard.MainWindowHandle)
    $null = Control 'Set up Strict mode on Android'
    $prepare = Control 'Prepare tools'
    $terms = (Control 'I accept the Android SDK License Agreement.').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
    if ($prepare.Current.IsEnabled -or $terms.Current.ToggleState -ne 'Off') { throw 'Unexpected initial license state.' }
    # Exercise the local checkbox without submitting the agreement or starting any downloads.
    $terms.Toggle()
    if (-not $prepare.Current.IsEnabled) { throw 'Prepare tools stayed disabled.' }
    $terms.Toggle()
    if ($prepare.Current.IsEnabled) { throw 'Prepare tools stayed enabled.' }
    "PASS: Phone Setup opened. Prepare tools followed the license checkbox. $(Screenshot)" |
        Set-Content C:\out\result.txt -Encoding utf8
} catch {
    "FAIL: $_" | Set-Content C:\out\result.txt -Encoding utf8
    New-Item C:\out\failed -ItemType File | Out-Null
} finally {
    if ($wizard -and -not $wizard.HasExited) { $null = $wizard.CloseMainWindow() }
    New-Item C:\out\done -ItemType File | Out-Null
    shutdown /s /t 3
}

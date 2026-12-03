# Runs inside Windows Sandbox (see run.ps1 -Installer). Installs a debug build of KeepTomorrow with its installer,
# locks it, fails an update and cuts one off on purpose, lets it update itself twice (the second update is broken),
# damages it and uninstalls it. Only looks up example.com.
$log = 'C:\out\result.txt'
$dir = 'C:\Program Files\KeepTomorrow'
$update = 'C:\ProgramData\KeepTomorrow\update'
$entry = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{2B74B892-34B5-41DB-99FB-BB2C3AA5BB99}_is1'
function Log($message) { $message | Out-File $log -Append -Encoding utf8 }
. C:\kt\sandbox\ask.ps1

function Setup($version, $name) {
    $arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCLOSEAPPLICATIONS /LOG=C:\out\$name.log"
    (Start-Process "C:\kt\app\KeepTomorrow-$version-setup.exe" $arguments -Wait -PassThru).ExitCode
}

function Lookup {
    Clear-DnsClientCache
    try { Resolve-DnsName example.com -Type A -DnsOnly -ErrorAction Stop | Out-Null; 'resolves' } catch { 'fails' }
}

# 'gone', or a few entries left in a folder.
function Left($folder) {
    if (Test-Path $folder) { "left with $((Get-ChildItem $folder -Force | Select-Object -First 3).Name -join ', ')" } else { 'gone' }
}

# The version setup recorded, the version of the files and which folder the service runs from, and whether it answers.
function Installed {
    Start-Sleep 5 # For the service to load its lists.
    $files = (Get-Item "$dir\KeepTomorrow.Service.exe" -ErrorAction SilentlyContinue).VersionInfo.FileVersion
    $service = Get-CimInstance Win32_Service -Filter "Name='KeepTomorrow'"
    $from = if ($service.ProcessId) {
        $process = Get-CimInstance Win32_Process -Filter "ProcessId=$($service.ProcessId)"
        if ($process.ExecutablePath) { Split-Path (Split-Path $process.ExecutablePath) -Leaf }
    }
    $status = try { (Ask @{ command = 'Status' } | ConvertFrom-Json).status } catch { $null }
    "setup says $((Get-ItemProperty $entry -ErrorAction SilentlyContinue).DisplayVersion), files $files, " +
        "service $($service.State) from $from, example.com $(Lookup), " +
        "locked $($status.locked), lists for $($status.available -join '+'), old folder $(Left "$dir.old"), " +
        "update left $(Test-Path $update)"
}

# A stand-in for our server where debug builds look for it, offering what's in C:\server. It logs what it hears.
$server = Start-Job {
    $listener = New-Object Net.HttpListener
    $listener.Prefixes.Add('http://127.0.0.1:8787/')
    $listener.Start()
    while ($true) {
        $context = $listener.GetContext()
        $path = $context.Request.Url.AbsolutePath
        "$($context.Request.HttpMethod) $path" | Out-File C:\out\server.txt -Append -Encoding utf8
        if ($path -match '^/windows/v1/[\w.-]+$' -and (Test-Path "C:\server$path" -PathType Leaf)) {
            $file = [IO.File]::OpenRead("C:\server$path")
            $context.Response.ContentLength64 = $file.Length
            $file.CopyTo($context.Response.OutputStream)
            $file.Dispose()
        } else {
            $context.Response.StatusCode = 404
        }
        $context.Response.Close()
    }
}

# Publishes an update on the stand-in. The service looks for one when it starts, and it's stopped meanwhile so it
# can't find half of one. Then this waits for the setup the service runs to finish.
function UpdateItself($version) {
    Stop-Service KeepTomorrow
    Remove-Item C:\server -Recurse -Force -ErrorAction SilentlyContinue
    Copy-Item "C:\kt\app\update-$version" C:\server -Recurse
    Start-Service KeepTomorrow
    $setup = { Get-Process 'KeepTomorrow-*-setup*' -ErrorAction SilentlyContinue }
    $deadline = (Get-Date).AddMinutes(10)
    while (-not (& $setup) -and (Get-Date) -lt $deadline) { Start-Sleep 1 }
    while ((& $setup) -and (Get-Date) -lt $deadline) { Start-Sleep 2 }
    Copy-Item "$update\*.log" C:\out -ErrorAction SilentlyContinue # Before the new version deletes it.
}

Log "install 0.0.1: exit $(Setup 0.0.1 install)"
Log "  $(Installed), start menu $(Test-Path "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\KeepTomorrow.lnk")"
Log "lock: $(Ask @{ command = 'Lock'; mode = 'WaitingPeriod' })"

# An update that can't go ahead, here because a file is in use.
$inUse = [IO.File]::Open("$dir\LICENSE", 'Open', 'Read', 'None')
Log "update to 0.0.2 with a file in use: exit $(Setup 0.0.2 failed-update)"
$inUse.Dispose()
Log "  $(Installed)"

# An update cut off while copying, as by a power cut: the old version runs on from KeepTomorrow.old, also after a
# restart, and the next update below finishes the job.
$cut = Start-Process 'C:\kt\app\KeepTomorrow-0.0.2-setup.exe' '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=C:\out\cut-update.log' -PassThru
while (-not $cut.HasExited -and -not ((Test-Path "$dir.old") -and @(Get-ChildItem $dir -ErrorAction SilentlyContinue).Count -ge 50)) {
    Start-Sleep -Milliseconds 100
}
Get-Process 'KeepTomorrow-0.0.2-setup*' -ErrorAction SilentlyContinue | Stop-Process -Force
Log "update to 0.0.2, cut off while copying: $(Installed)"
Restart-Service KeepTomorrow
Log "  after a restart: $(Installed)"

# Locked, it updates itself: the service fetches 0.0.2, checks it and runs its setup.
UpdateItself 0.0.2
Start-Sleep 30 # The new version deletes the setup once it's done.
Log "update itself to 0.0.2: $(Installed), safety net $([bool](Get-ScheduledTask KeepTomorrow -ErrorAction SilentlyContinue))"

# An update whose service doesn't start puts the old version back, and isn't tried again before the next day, not
# even after a restart.
UpdateItself 0.0.3
Log "update itself to 0.0.3, whose service can't start: $(Installed)"
Restart-Service KeepTomorrow
Start-Sleep 20
Log "  setups fetched in all: $(@(Select-String -Path C:\out\server.txt -Pattern 'setup\.exe$').Count)"

# Uninstalling lifts the lock and removes everything else, even with a damaged file. Then it keeps the data.
Stop-Service KeepTomorrow
Set-Content "$dir\KeepTomorrow.Filter.dll" 'damaged'
Log "uninstall a damaged install: exit $((Start-Process "$dir\unins000.exe" '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LOG=C:\out\uninstall.log' -Wait -PassThru).ExitCode)"
$deadline = (Get-Date).AddMinutes(2)
while ((Test-Path $entry) -and (Get-Date) -lt $deadline) { Start-Sleep 2 }
Log ("  setup entry $(Test-Path $entry), folder $(Left $dir), service $([bool](Get-Service KeepTomorrow -ErrorAction SilentlyContinue)), " +
    "data $(Test-Path C:\ProgramData\KeepTomorrow), our admin $([bool](Get-LocalUser KeepTomorrowAdmin -ErrorAction SilentlyContinue)), " +
    "safety net $([bool](Get-ScheduledTask KeepTomorrow -ErrorAction SilentlyContinue)), example.com $(Lookup)")

Stop-Job $server
Get-Content C:\out\server.txt -ErrorAction SilentlyContinue | ForEach-Object { Log "  server heard: $_" }
New-Item C:\out\done -ItemType File | Out-Null
shutdown /s /t 3

# Runs inside Windows Sandbox (see run.ps1). Only looks up example.org, which debug builds
# block, example.com, and example.net, which a test list puts in a category. Never gambling sites.
$log = 'C:\out\result.txt'
$redirect = 'HKLM:\SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig\KeepTomorrow'
function Log($message) { $message | Out-File $log -Append -Encoding utf8 }

function WaitFor($description, [scriptblock]$ready) {
    $deadline = (Get-Date).AddSeconds(90)
    do {
        if (& $ready) { return }
        Start-Sleep 1
    } while ((Get-Date) -lt $deadline)
    Log "FAIL: timed out waiting for $description"
    New-Item C:\out\failed -ItemType File -Force | Out-Null
}

# -Cached keeps what Windows has cached, to see a list change reach names it already looked up.
function Lookup($name, [switch]$Cached) {
    if (-not $Cached) { Clear-DnsClientCache }
    try { Resolve-DnsName $name -Type A -DnsOnly -ErrorAction Stop | Out-Null; 'resolves' } catch { 'blocked' }
}

function EdgeDnsFailed($netLog, $domain) {
    try { $trace = Get-Content -LiteralPath $netLog -Raw -ErrorAction Stop | ConvertFrom-Json -ErrorAction Stop }
    catch { Log "Edge DNS trace unavailable: $($_.Exception.Message)"; return $false }
    $requests = @($trace.events | Where-Object { $_.type -eq $trace.constants.logEventTypes.HOST_RESOLVER_MANAGER_REQUEST })
    $hostPattern = '^(?:https?://)?' + [regex]::Escape($domain) + '(?::\d+)?/?$'
    $starts = @($requests | Where-Object { $_.params.host -match $hostPattern } | ForEach-Object { $_.source.id })
    # Chromium records ERR_NAME_NOT_RESOLVED on the matching lookup's end event.
    return [bool]($requests | Where-Object { $_.source.id -in $starts -and $_.params.net_error -eq -105 })
}

function Edge($name, [uri]$url, $flags = '', $marker = '<title>Example Domain</title>') {
    $browser = 'C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe'
    foreach ($attempt in 1, 2) {
        $prefix = "C:\out\edge-$name-$attempt"
        $options = "--headless=new --disable-gpu --no-first-run --disable-background-networking --disable-extensions --user-data-dir=C:\edge-$([guid]::NewGuid())"
        if ($name -eq 'blocked') { $options += " --log-net-log=$prefix.json" }
        $timer = [Diagnostics.Stopwatch]::StartNew()
        try {
            $edge = Start-Process $browser "$options $flags --dump-dom $($url.AbsoluteUri)" -PassThru `
                -RedirectStandardOutput "$prefix.html" -RedirectStandardError "$prefix.stderr" -ErrorAction Stop
        } catch { Log "Edge $name could not start: $($_.Exception.Message)"; return 'launch failed' }
        $null = $edge.Handle
        if (-not $edge.WaitForExit(90000)) {
            taskkill /PID $edge.Id /T /F | Out-Null
            $result = 'timeout'
        } else {
            $dom = Get-Content -LiteralPath "$prefix.html" -Raw
            if ($edge.ExitCode -ne 0) { $result = "exit $($edge.ExitCode)" }
            elseif ($dom -and $dom.Contains($marker)) { $result = 'loads' }
            elseif ($name -eq 'blocked' -and (EdgeDnsFailed "$prefix.json" $url.Host)) { $result = 'does not load' }
            elseif (-not $dom) { $result = 'no output' }
            else { $result = 'unexpected page' }
        }
        Log "Edge $name attempt $attempt ($([int]$timer.Elapsed.TotalSeconds)s): $result; see edge-$name-$attempt.stderr"
        if ($result -notin 'timeout', 'no output') { return $result }
    }
    return $result
}

# Opens the app and saves a screenshot of its page next to the results.
Add-Type -AssemblyName System.Windows.Forms, System.Drawing
function App($name) {
    $app = Start-Process "$dir\KeepTomorrow.exe" -PassThru
    Start-Sleep 6
    $bounds = [Windows.Forms.Screen]::PrimaryScreen.Bounds
    $shot = New-Object Drawing.Bitmap $bounds.Width, $bounds.Height
    $graphics = [Drawing.Graphics]::FromImage($shot)
    $graphics.CopyFromScreen($bounds.Location, [Drawing.Point]::Empty, $bounds.Size)
    $shot.Save("C:\out\app-$name.png")
    $graphics.Dispose(); $shot.Dispose()
    Stop-Process -Id $app.Id -Force
    "see app-$name.png"
}

function State {
    $service = (Get-Service KeepTomorrow -ErrorAction SilentlyContinue).Status
    $rules = @(Get-NetFirewallRule -Group KeepTomorrow -ErrorAction SilentlyContinue).Count
    $edge = (Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' -ErrorAction SilentlyContinue).DnsOverHttpsMode
    $safeMode = Test-Path 'HKLM:\SYSTEM\CurrentControlSet\Control\SafeBoot\Network\KeepTomorrow'
    $proxy = (Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' -ErrorAction SilentlyContinue).ProxySettings
    $perUser = (Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows\CurrentVersion\Internet Settings' -ErrorAction SilentlyContinue).ProxySettingsPerUser
    "service=$service redirect=$(Test-Path $redirect) firewallRules=$rules edgePolicy=$edge edgeProxy=$proxy userProxies=$(if ($perUser -eq 0) { 'off' } else { 'on' }) safeMode=$safeMode"
}

# The safety net's daily task, and a wait for a run of it to end.
function SafetyNet {
    $task = Get-ScheduledTask KeepTomorrow -ErrorAction SilentlyContinue
    if (-not $task) { return 'no task' }
    "task runs as $($task.Principal.UserId), every $($task.Triggers[0].DaysInterval) day: $($task.Actions[0].Arguments -replace '.*-File ', '-File ') alive=$(Test-Path "$folder\alive")"
}
function WaitForTask {
    Start-Sleep 5
    $deadline = (Get-Date).AddMinutes(12)
    while ((Get-ScheduledTask KeepTomorrow -ErrorAction SilentlyContinue).State -eq 'Running' -and (Get-Date) -lt $deadline) { Start-Sleep 10 }
}

# A stand-in for Tor Browser and the like, which debug builds also close while the PC is locked.
Copy-Item C:\Windows\System32\cmd.exe C:\Users\Public\kt-bypass-test.exe
function BypassApp {
    $app = Start-Process C:\Users\Public\kt-bypass-test.exe '/c ping -n 20 127.0.0.1' -WindowStyle Hidden -PassThru
    Start-Sleep 6
    if ($app.HasExited) { 'closed' } else { Stop-Process -Id $app.Id -Force; 'runs' }
}

# A standard user, who only exists inside this sandbox. Before KeepTomorrow is installed, it makes the
# service's folder and leaves a file there that it may open, to try to keep a way in.
$password = [guid]::NewGuid().ToString() + 'Aa1!'
New-LocalUser kttest -Password (ConvertTo-SecureString $password -AsPlainText -Force) | Out-Null
$credential = New-Object PSCredential('kttest', (ConvertTo-SecureString $password -AsPlainText -Force))
function AsUser($script) {
    $script | Out-File C:\Users\Public\as-user.ps1 -Encoding utf8
    $user = Start-Process powershell '-NoProfile -ExecutionPolicy Bypass -File C:\Users\Public\as-user.ps1' -Credential $credential `
        -WorkingDirectory C:\Users\Public -LoadUserProfile -PassThru
    $user.WaitForExit(120000) | Out-Null
}
$folder = 'C:\ProgramData\KeepTomorrow'
AsUser @'
New-Item C:\ProgramData\KeepTomorrow -ItemType Directory | Out-Null
'' | Out-File C:\ProgramData\KeepTomorrow\lock.json.new
icacls C:\ProgramData\KeepTomorrow\lock.json.new /grant 'kttest:(F)'
'@
Log "made by the standard user first: folder owner=$((Get-Acl $folder).Owner) lock.json.new=$(Test-Path "$folder\lock.json.new")"

# Install like a user would, from Program Files.
$dir = 'C:\Program Files\KeepTomorrow'
Copy-Item C:\kt\app $dir -Recurse
& "$dir\KeepTomorrow.Service.exe" install
Log "install exit: $LASTEXITCODE"
$policiesReady = { (State) -like 'service=Running redirect=True firewallRules=4 edgePolicy=off *userProxies=off safeMode=True' }
WaitFor 'the installed protection settings' $policiesReady
Log "after install: $(State) folderOwner=$((Get-Acl $folder).Owner)"
Log "example.org: $(Lookup example.org), example.com: $(Lookup example.com)"
$marker = "KeepTomorrow-$([guid]::NewGuid())"
"<p>$marker</p>" | Set-Content C:\edge-ready.html -Encoding ascii
$warm = Edge local file:///C:/edge-ready.html -marker $marker
$blockedPage = Edge blocked http://example.org
$allowedPage = Edge allowed http://example.com
$proxyPage = Edge proxy http://example.com '--proxy-server=127.0.0.1:9'
Log "Edge example.org: $blockedPage, example.com: $allowedPage"
Log "Edge told to use a proxy that isn't there, example.com: $proxyPage"
if ($warm -ne 'loads' -or $blockedPage -ne 'does not load' -or $allowedPage -ne 'loads' -or $proxyPage -ne 'loads') {
    New-Item C:\out\failed -ItemType File -Force | Out-Null
}
$times = 1..5 | ForEach-Object { Clear-DnsClientCache; [int](Measure-Command { Resolve-DnsName www.wikipedia.org -DnsOnly -ErrorAction SilentlyContinue }).TotalMilliseconds }
Log "lookup times (ms): $($times -join ', ')"

# The standard user tries to switch it off.
$networkDns = (Get-DnsClientServerAddress -AddressFamily IPv4 | Where-Object ServerAddresses | Select-Object -First 1).ServerAddresses[0]
AsUser @"
`$o = 'C:\Users\Public\user-result.txt'
function Attempt(`$label, `$action) {
    try { & `$action 2>&1 | Out-Null; if (`$LASTEXITCODE) { throw 'failed' }; "`$label : ALLOWED" } catch { "`$label : refused" }
}
"admin: `$(([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators'))" | Out-File `$o
"DNS straight to the network: `$((nslookup -timeout=2 example.com $networkDns 2>&1 | Out-String) -match 'timed out')" | Out-File `$o -Append
"DNS straight to 9.9.9.9: `$((nslookup -timeout=2 example.com 9.9.9.9 2>&1 | Out-String) -match 'timed out')" | Out-File `$o -Append
"example.org: `$(try { [Net.Dns]::GetHostAddresses('example.org') | Out-Null; 'resolves' } catch { 'blocked' })" | Out-File `$o -Append
"example.com: `$(try { [Net.Dns]::GetHostAddresses('example.com') | Out-Null; 'resolves' } catch { 'blocked' })" | Out-File `$o -Append
Attempt 'stop the service' { sc.exe stop KeepTomorrow } | Out-File `$o -Append
Attempt 'kill the service' { Stop-Process -Name KeepTomorrow.Service -Force -ErrorAction Stop } | Out-File `$o -Append
Attempt 'delete the DNS redirect' { Remove-Item '$redirect' -ErrorAction Stop } | Out-File `$o -Append
Attempt 'delete the firewall rules' { Remove-NetFirewallRule -Group KeepTomorrow -ErrorAction Stop } | Out-File `$o -Append
Attempt 'change the Edge policy' { Set-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Edge' DnsOverHttpsMode automatic -ErrorAction Stop } | Out-File `$o -Append
Attempt 'change the adapter DNS' { Set-DnsClientServerAddress -InterfaceAlias Ethernet -ServerAddresses 9.9.9.9 -ErrorAction Stop } | Out-File `$o -Append
"@
Log '== standard user'
Get-Content C:\Users\Public\user-result.txt -ErrorAction SilentlyContinue | ForEach-Object { Log "  $_" }
Log "after the user's tries: $(State)"

# It repairs itself and comes back after a crash.
Remove-Item $redirect
Remove-NetFirewallRule -Group KeepTomorrow
Restart-Service KeepTomorrow
WaitFor 'the restored protection settings' $policiesReady
Log "after deleting settings and restarting: $(State)"
Stop-Process -Name KeepTomorrow.Service -Force
Start-Sleep 8
Log "after a crash: $(State)"
Log "example.org: $(Lookup example.org), example.com: $(Lookup example.com)"
# A job that fails ends the service with an error too, so Windows restarts it. Here the filter fails while another
# program holds its port.
Stop-Service KeepTomorrow
$port = [Net.Sockets.UdpClient]::new([Net.IPEndPoint]::new([Net.IPAddress]::Loopback, 53))
$since = Get-Date
Start-Service KeepTomorrow
Start-Sleep 15
$ended = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; Id = 7031; StartTime = $since } -ErrorAction SilentlyContinue |
    Where-Object Message -like '*KeepTomorrow*').Count
$port.Dispose()
Start-Sleep 10
Log "port 53 taken: ended with an error $ended times; once it's free: $(State)"
Log "example.org: $(Lookup example.org), example.com: $(Lookup example.com)"

# The lock. This script's account (the sandbox's only admin) is the one being locked.
Copy-Item C:\kt\sandbox\ask.ps1 C:\Users\Public\ask.ps1
. C:\Users\Public\ask.ps1
function Admins { (Get-LocalGroupMember -SID S-1-5-32-544 | ForEach-Object { $_.Name.Split('\')[-1] }) -join ', ' }
function SignsInAsAdmin($code) {
    Remove-Item C:\Users\Public\recovery.txt -ErrorAction SilentlyContinue
    try {
        $admin = New-Object PSCredential('KeepTomorrowAdmin', (ConvertTo-SecureString $code -AsPlainText -Force))
        $check = Start-Process cmd '/c whoami /groups > C:\Users\Public\recovery.txt' -Credential $admin -WorkingDirectory C:\Users\Public -PassThru
        $check.WaitForExit(30000) | Out-Null
        (Get-Content C:\Users\Public\recovery.txt -Raw -ErrorAction Stop) -match 'S-1-5-32-544'
    } catch { $false }
}
Log '== lock'
Log "status: $(Ask @{ command = 'Status' })"
Log "app before locking: $(App unlocked)"
Log "bypass test app before locking: $(BypassApp)"

# Restriction levels: Light -> Standard -> Strict (upgrades need no unlock), then Strict -> Standard (needs PIN).
Log '== restriction levels'
$light = Ask @{ command = 'Lock'; level = 'Light'; categories = @('Crypto') } | ConvertFrom-Json
Log "light: ok=$($light.ok) level=$($light.status.level) admins=$(Admins) state=$(State) bypass=$(BypassApp)"
Log "light toggle categories off without unlock: $(Ask @{ command = 'SetCategories'; categories = @() })"
$std = Ask @{ command = 'Lock'; level = 'Standard'; mode = 'TrustedPerson'; newPin = '2580' } | ConvertFrom-Json
Log "upgrade light -> standard: ok=$($std.ok) level=$($std.status.level) admins=$(Admins) state=$(State) bypass=$(BypassApp)"
Log "standard remove without unlock: $(Ask @{ command = 'Remove' })"
$upStrict = Ask @{ command = 'Lock'; level = 'Strict' } | ConvertFrom-Json
Log "upgrade standard -> strict (no PIN): ok=$($upStrict.ok) level=$($upStrict.status.level) recoveryCode=$(if ($upStrict.recoveryCode) { 'given' } else { 'missing' }) admins=$(Admins) safetyNet=$(SafetyNet)"
Log "strict downgrade without PIN: $(Ask @{ command = 'Lock'; level = 'Standard' })"
$downStd = Ask @{ command = 'Lock'; pin = '2580'; level = 'Standard' } | ConvertFrom-Json
Log "downgrade strict -> standard with PIN: ok=$($downStd.ok) level=$($downStd.status.level) admins=$(Admins) safetyNet=$(SafetyNet)"
Log "remove standard with PIN: $(Ask @{ command = 'Remove'; pin = '2580' })"

New-LocalUser kttest2 -Password (ConvertTo-SecureString $password -AsPlainText -Force) | Out-Null
Add-LocalGroupMember -SID S-1-5-32-544 -Member kttest2
Log "lock with a second admin around: $(Ask @{ command = 'Lock'; mode = 'TrustedPerson'; newPin = '2580' })"
Remove-LocalGroupMember -SID S-1-5-32-544 -Member kttest2
# Debug builds talk to 127.0.0.1:8787, where nothing answers yet: locking mustn't wait for the server.
$contact = @{ email = 'delivered@resend.dev'; name = 'Sam'; consent = $true }
$locked = Ask @{ command = 'Lock'; mode = 'TrustedPerson'; newPin = '2580'; categories = @('Crypto'); contact = $contact } | ConvertFrom-Json
Log "lock: ok=$($locked.ok) recoveryCode=$(if ($locked.recoveryCode) { 'given' } else { 'missing' }) status=$($locked.status | ConvertTo-Json -Compress)"
Log "admins now: $(Admins)"
Log "recovery code signs in as an admin: $(SignsInAsAdmin $locked.recoveryCode)"
Log "app while locked: $(App locked)"
Log "bypass test app while locked: $(BypassApp)"
Log "safety net: $(SafetyNet)"

# Categories. A test list stands in for skin markets, so only example.net is looked up.
'example.net' | Out-File "$dir\lists\categories\skins.txt" -Encoding ascii
Log "example.net before: $(Lookup example.net)"
Log "switch skins on: $(Ask @{ command = 'SetCategories'; categories = @('Crypto', 'Skins') })"
Log "example.net now: $(Lookup example.net -Cached)"
Log "switch skins off without an unlock: $(Ask @{ command = 'SetCategories'; categories = @('Crypto') })"

AsUser @'
. C:\Users\Public\ask.ps1
$o = 'C:\Users\Public\user-lock.txt'
"read the lock file: $(try { Get-Content C:\ProgramData\KeepTomorrow\lock.json -ErrorAction Stop | Out-Null; 'ALLOWED' } catch { 'refused' })" | Out-File $o
"read the email settings: $(try { Get-Content C:\ProgramData\KeepTomorrow\alerts.json -ErrorAction Stop | Out-Null; 'ALLOWED' } catch { 'refused' })" | Out-File $o -Append
"unlock with a wrong PIN: $(Ask @{ command = 'Unlock'; pin = '1111' })" | Out-File $o -Append
"remove without an unlock: $(Ask @{ command = 'Remove' })" | Out-File $o -Append
"switch the categories off: $(Ask @{ command = 'SetCategories'; categories = @() })" | Out-File $o -Append
"lock again: $(Ask @{ command = 'Lock'; mode = 'WaitingPeriod' })" | Out-File $o -Append
'@
Get-Content C:\Users\Public\user-lock.txt -ErrorAction SilentlyContinue | ForEach-Object { Log "  standard user: $_" }

Log "wrong PIN: $(Ask @{ command = 'Unlock'; pin = '0000' })"
Log "wrong PIN: $(Ask @{ command = 'Unlock'; pin = '0000' })"
Log "right PIN after 3 wrong ones: $(Ask @{ command = 'Unlock'; pin = '2580' })"
Start-Sleep 31
Log "right PIN after waiting: $(Ask @{ command = 'Unlock'; pin = '2580' })"
Log "switch skins off with the PIN: $(Ask @{ command = 'SetCategories'; pin = '2580'; categories = @('Crypto') })"
Log "example.net now: $(Lookup example.net -Cached)"
Log "server unreachable for a while: service=$((Get-Service KeepTomorrow).Status) trusted=$((Ask @{ command = 'Status' } | ConvertFrom-Json).status.trusted) example.org: $(Lookup example.org)"
Log "ask for an unlock without the server's time: $(Ask @{ command = 'RequestUnlock' })"

# A stand-in for our server where debug builds look for it, so nothing reaches the real one. It logs what it hears.
$server = Start-Job {
    $secret = 'ab' * 32
    $listener = New-Object Net.HttpListener
    $listener.Prefixes.Add('http://127.0.0.1:8787/')
    $listener.Start()
    New-Item C:\out\server-ready -ItemType File | Out-Null
    while ($true) {
        $context = $listener.GetContext()
        $request = $context.Request
        $call = "$($request.HttpMethod) $($request.Url.AbsolutePath)"
        $body = (New-Object IO.StreamReader($request.InputStream)).ReadToEnd()
        "$call $body" | Out-File C:\out\server.txt -Append -Encoding utf8
        $answer = if ($call -eq 'POST /api/devices') { $context.Response.StatusCode = 201; "{`"id`":`"0b6f3c1e-5d2a-4e8f-9a7b-1c2d3e4f5a6b`",`"secret`":`"$secret`"}" }
            elseif ($call -notlike '* /api/devices/*') { $context.Response.StatusCode = 404; '{}' }
            elseif ($request.Headers['Authorization'] -ne "Bearer $secret") { $context.Response.StatusCode = 401; '{}' }
            elseif ($request.HttpMethod -eq 'GET') { '{"trusted":{"email":"delivered@resend.dev","name":"Sam","confirmed":false}}' }
            else { '{"ok":true}' }
        $bytes = [Text.Encoding]::UTF8.GetBytes($answer)
        if ($request.HttpMethod -ne 'HEAD') { $context.Response.OutputStream.Write($bytes, 0, $bytes.Length) }
        $context.Response.Close()
    }
}
WaitFor 'the local test server' { Test-Path C:\out\server-ready }
Log "send the confirm email again: $(Ask @{ command = 'ResendConfirmEmail' })"
WaitFor 'trusted-person registration' {
    (Test-Path "$folder\server.json") -and (Ask @{ command = 'Status' } | ConvertFrom-Json).status.trusted -eq 'Waiting'
}
Log "trusted person once the server answers: $((Ask @{ command = 'Status' } | ConvertFrom-Json).status.trusted)"
Log "this PC's secret saved: $(Test-Path "$folder\server.json")"
AsUser @'
$o = 'C:\Users\Public\user-files.txt'
"read this PC's secret: $(try { Get-Content C:\ProgramData\KeepTomorrow\server.json -ErrorAction Stop | Out-Null; 'ALLOWED' } catch { 'refused' })" | Out-File $o
icacls C:\ProgramData\KeepTomorrow /grant 'kttest:(F)' | Out-Null
"open the service's folder to itself: $(if ($LASTEXITCODE) { 'refused' } else { 'ALLOWED' })" | Out-File $o -Append
'@
Get-Content C:\Users\Public\user-files.txt -ErrorAction SilentlyContinue | ForEach-Object { Log "  standard user: $_" }
Log "the app comes to the front: $(Ask @{ command = 'Refresh' })"
Start-Sleep 3
Log "ask for an unlock: $(Ask @{ command = 'RequestUnlock' })"
Start-Sleep 3
Log "cancel it: $(Ask @{ command = 'CancelUnlock' })"
Start-Sleep 3

# Changing who can unlock it gives a new recovery code and keeps the categories, and here the emails.
$changed = Ask @{ command = 'Lock'; pin = '2580'; mode = 'TrustedPerson'; newPin = '1470'; contact = $contact } | ConvertFrom-Json
Log "change the PIN: ok=$($changed.ok) recoveryCode=$(if ($changed.recoveryCode) { 'given' } else { 'missing' }) status=$($changed.status | ConvertTo-Json -Compress)"
Log "old recovery code signs in: $(SignsInAsAdmin $locked.recoveryCode), new one: $(SignsInAsAdmin $changed.recoveryCode)"
Log "remove with the old PIN: $(Ask @{ command = 'Remove'; pin = '2580' })"
Log "remove with the new PIN: $(Ask @{ command = 'Remove'; pin = '1470' })"
Log "admins now: $(Admins), lock file: $(Test-Path C:\ProgramData\KeepTomorrow\lock.json)"
Start-Sleep 3
Stop-Job $server
Get-Content C:\out\server.txt -ErrorAction SilentlyContinue | ForEach-Object { Log "  server heard: $_" }

Log "lock with waiting period: $(Ask @{ command = 'Lock'; mode = 'WaitingPeriod' })"
Log "safety net: $(SafetyNet)"
Log "request unlock: $(Ask @{ command = 'RequestUnlock' })"

# Setting this PC's clock past the wait doesn't open it: the service counts by the server's time.
Stop-Service vmictimesync, W32Time -Force -ErrorAction SilentlyContinue
Set-Date (Get-Date).AddDays(8) | Out-Null
Log "8 days later by this PC's clock ($(Get-Date -Format yyyy-MM-dd)): ready=$((Ask @{ command = 'Status' } | ConvertFrom-Json).status.ready), remove: $(Ask @{ command = 'Remove' })"
Set-Date (Get-Date).AddDays(-8) | Out-Null
Log "cancel request: $(Ask @{ command = 'CancelUnlock' })"
Log "admins now: $(Admins)"

# While the service runs, the safety net's daily run leaves the lock alone.
WaitForTask # A run the clock change may have started.
Start-ScheduledTask KeepTomorrow
WaitForTask
Log "safety net run while the service runs: $(SafetyNet), admins: $(Admins), lock file: $(Test-Path "$folder\lock.json")"

# Once the service has been gone as long as the wait (here: stopped, its last sign of life 8 days old),
# the next run gives the PC back, after waiting 10 minutes for a sign of life.
Stop-Service KeepTomorrow
(Get-Item "$folder\alive").LastWriteTimeUtc = [DateTime]::UtcNow.AddDays(-8)
Start-ScheduledTask KeepTomorrow
WaitForTask
$ourAdmin = [bool](Get-LocalUser KeepTomorrowAdmin -ErrorAction SilentlyContinue)
Log "after the service was gone 8 days: $(SafetyNet), admins: $(Admins), our admin: $ourAdmin, redirect: $(Test-Path $redirect), lock file: $(Test-Path "$folder\lock.json")"
Log "example.com: $(Lookup example.com)"
Start-Service KeepTomorrow
Start-Sleep 8
Log "lock again: ok=$((Ask @{ command = 'Lock'; mode = 'WaitingPeriod' } | ConvertFrom-Json).ok), admins: $(Admins), $(SafetyNet)"

# Uninstalling (only possible with admin rights, e.g. the recovery code) also lifts the lock.
& "$dir\KeepTomorrow.Service.exe" uninstall
Log "uninstall exit: $LASTEXITCODE"
Start-Sleep 3
Log "after uninstall: $(State), admins: $(Admins), service folder: $(Test-Path C:\ProgramData\KeepTomorrow), safety net: $(SafetyNet)"
Log "example.org: $(Lookup example.org), example.com: $(Lookup example.com)"

New-Item C:\out\done -ItemType File | Out-Null
shutdown /s /t 3

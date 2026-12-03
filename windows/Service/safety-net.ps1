# KeepTomorrow's safety net (see SafetyNet.cs). While the PC is locked, Windows runs it daily as SYSTEM.
# If the service hasn't run for as many days as an unlock takes, it lifts the lock: the user gets their
# admin rights back, and Windows stops sending names to the filter that's gone.
param([Parameter(Mandatory)][string]$User, [Parameter(Mandatory)][int]$Days)

# The service touches this file every 5 minutes, once it has been running that long.
$alive = Join-Path $PSScriptRoot 'alive'
function Fresh { (Test-Path $alive) -and ([DateTime]::UtcNow - (Get-Item $alive).LastWriteTimeUtc).TotalDays -lt $Days }

# Right after the PC was off or asleep for long, a working service needs a few minutes to touch it.
foreach ($check in 1..20) {
    if (Fresh) { exit }
    Start-Sleep 30 # Doesn't count while the PC sleeps.
}
if (Fresh) { exit }

Add-LocalGroupMember -SID S-1-5-32-544 -Member $User -ErrorAction SilentlyContinue # Administrators
Remove-Item HKLM:\SYSTEM\CurrentControlSet\Services\Dnscache\Parameters\DnsPolicyConfig\KeepTomorrow -ErrorAction SilentlyContinue
Clear-DnsClientCache
Remove-LocalUser KeepTomorrowAdmin -ErrorAction SilentlyContinue
Remove-Item (Join-Path $PSScriptRoot 'lock.json'), (Join-Path $PSScriptRoot 'admin-password') -ErrorAction SilentlyContinue
Unregister-ScheduledTask KeepTomorrow -Confirm:$false

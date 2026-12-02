# Tests the Windows service in Windows Sandbox, never on this PC. Run from the repo:
#   powershell -ExecutionPolicy Bypass -File windows\sandbox\run.ps1
# It publishes a debug build of the service (which also blocks example.org) and the app, starts a
# sandbox that runs inside.ps1, waits for the result and prints it. The sandbox shuts itself down.
$ErrorActionPreference = 'Stop'
$work = Join-Path $env:TEMP 'keeptomorrow-sandbox'
$app = Join-Path $work 'app'
$out = Join-Path $work 'out'
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $out | Out-Null

foreach ($project in 'Service\Service.csproj', 'App\App.csproj') {
    dotnet publish "$PSScriptRoot\..\$project" -c Debug -r win-x64 --self-contained -o $app | Out-Null
    if ($LASTEXITCODE) { throw "Building $project failed." }
}

@"
<Configuration>
  <MappedFolders>
    <MappedFolder><HostFolder>$app</HostFolder><SandboxFolder>C:\kt\app</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$PSScriptRoot</HostFolder><SandboxFolder>C:\kt\sandbox</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$out</HostFolder><SandboxFolder>C:\out</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -ExecutionPolicy Bypass -File C:\kt\sandbox\inside.ps1</Command></LogonCommand>
</Configuration>
"@ | Out-File "$work\test.wsb" -Encoding utf8
Start-Process "$work\test.wsb"

$deadline = (Get-Date).AddMinutes(10)
while (-not (Test-Path "$out\done") -and (Get-Date) -lt $deadline) { Start-Sleep 5 }
Get-Content "$out\result.txt"
"Screenshots of the app: $out"

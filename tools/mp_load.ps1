<#
.SYNOPSIS
  0.19 multiplayer load test (docs/PERFORMANCE.md "0.19"; optional, not part of tools/mp_test.ps1).

.DESCRIPTION
  Starts a dedicated server ("--server", bound to 127.0.0.1 on a free UDP port, temporary saves) with a
  populated world (--bench-populate=<Preset>: workers in camps, buildings, enemies) and "[server] load:"
  lines every 5 s (--server-stats: authority tick median/p95/p99/max, bytes and packets per guest and
  second, Welcome size). Then one headless process with N bot clients (--bench-clients=N, src/Tour/BenchBots.cs)
  joins, walks circles, pings and orders workers for -Seconds. Prints the server lines while the bots were
  connected, the bots' summary (bytes per client, unit poses, moves, Welcome size, RTT) and writes
  <RunDir>\mp_load.json. Exit code 0 when every bot joined and stayed connected.

.PARAMETER Clients  Bot clients (1..64, default 8).
.PARAMETER Preset   Population of the server world: small, large or huge (LoadBench presets).
.PARAMETER Size     World edge in metres (default: the preset's).
.PARAMETER Seconds  Measured seconds with all bots connected (default 30).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\mp_load.ps1 -Clients 16 -Preset large -Seconds 30
#>
param(
    [string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe",
    [string]$RunDir = "",
    [int]$Clients = 8,
    [string]$Preset = "small",
    [int]$Size = 0,
    [int]$Seconds = 30
)

$ErrorActionPreference = 'Stop'
$Project = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path $Godot)) { throw "Godot not found: $Godot" }
if (-not $RunDir) { $RunDir = Join-Path ([IO.Path]::GetTempPath()) ('gw_mpload_' + (Get-Date -Format 'yyyyMMdd_HHmmss')) }
New-Item -ItemType Directory -Force $RunDir | Out-Null
$RunDir = (Resolve-Path $RunDir).Path
[Console]::OutputEncoding = [Text.Encoding]::UTF8
Write-Host "run folder: $RunDir"
$Inv = [Globalization.CultureInfo]::InvariantCulture

function Get-FreeUdpPort {
    $u = New-Object Net.Sockets.UdpClient (New-Object Net.IPEndPoint ([Net.IPAddress]::Loopback, 0))
    $port = $u.Client.LocalEndPoint.Port
    $u.Close()
    return $port
}

function Read-Log([string]$path) {
    if (-not (Test-Path $path)) { return @() }
    $fs = [IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
    try { $text = (New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8)).ReadToEnd() } finally { $fs.Close() }
    return $text -split "`r?`n"
}

$sizes = @{ small = 10000; large = 25000; huge = 100000 }
if ($Size -le 0) { $Size = $sizes[$Preset]; if (-not $Size) { $Size = 10000 } }
$port = Get-FreeUdpPort
$saves = Join-Path $RunDir 'saves'
New-Item -ItemType Directory -Force $saves | Out-Null
$settings = Join-Path $RunDir 'server.settings.json'
[IO.File]::WriteAllText($settings, '{ "autosaveMinutes": 0 }')
$stop = Join-Path $RunDir 'stop.txt'
$serverOut = Join-Path $RunDir 'server.out'
$botsOut = Join-Path $RunDir 'bots.out'

$serverArgs = @('--headless', '--path', $Project, '--', '--server', '--world=Lasttest', '--seed=4242', "--size=$Size", "--port=$port", '--bind=127.0.0.1',
    "--max-players=$($Clients + 2)", "--saves=$saves", "--settings=$settings", '--server-stats=5', "--bench-populate=$Preset", "--stop-file=$stop", '--quit-after=900')
$server = Start-Process -FilePath $Godot -ArgumentList $serverArgs -RedirectStandardOutput $serverOut -RedirectStandardError "$serverOut.err" -PassThru -NoNewWindow
$null = $server.Handle
Write-Host ("{0:HH:mm:ss} server started (pid {1}), port {2}, world {3} m, population '{4}'" -f (Get-Date), $server.Id, $port, $Size, $Preset)
$ready = $false
$deadline = (Get-Date).AddSeconds(180)
while ((Get-Date) -lt $deadline -and -not $server.HasExited) {
    if (Read-Log $serverOut | Where-Object { $_ -match '^\[server\] ready' }) { $ready = $true; break }
    Start-Sleep -Milliseconds 500
}
if (-not $ready) { Write-Host "server did not start, see $serverOut"; if (-not $server.HasExited) { Stop-Process -Id $server.Id -Force }; exit 2 }
Read-Log $serverOut | Where-Object { $_ -match '^\[bench-load\] populated' } | ForEach-Object { Write-Host $_ }
Start-Sleep -Seconds 10 # a few idle "[server] load:" lines without guests (the baseline)
$before = @(Read-Log $serverOut | Where-Object { $_ -match '^\[server\] load:' }).Count

$botArgs = @('--headless', '--path', $Project, '--', "--bench-clients=$Clients", "--join=127.0.0.1:$port", "--bench-seconds=$Seconds")
$bots = Start-Process -FilePath $Godot -ArgumentList $botArgs -RedirectStandardOutput $botsOut -RedirectStandardError "$botsOut.err" -PassThru -NoNewWindow
$null = $bots.Handle
Write-Host ("{0:HH:mm:ss} {1} bot clients started (pid {2}), {3} s" -f (Get-Date), $Clients, $bots.Id, $Seconds)
if (-not $bots.WaitForExit(($Seconds + 120) * 1000)) { Write-Host "bots did not finish, stopping them"; Stop-Process -Id $bots.Id -Force }
$botExit = $bots.ExitCode
[IO.File]::WriteAllText($stop, 'stop')
if (-not $server.WaitForExit(60000)) { Stop-Process -Id $server.Id -Force }

$lines = Read-Log $serverOut | Where-Object { $_ -match '^\[server\] load:' }
$idle = $lines | Select-Object -First $before | Select-Object -Last 2
$loaded = $lines | Select-Object -Skip $before | Where-Object { $_ -match "guests=$Clients " }
Write-Host "-- server without guests:"
$idle | ForEach-Object { Write-Host "   $_" }
Write-Host "-- server with $Clients guests:"
$loaded | ForEach-Object { Write-Host "   $_" }
$botLines = Read-Log $botsOut | Where-Object { $_ -match '^\[mpload\]' }
$summary = $botLines | Where-Object { $_ -match 'summary' } | Select-Object -First 1
$botLines | Where-Object { $_ -match 'joined|summary|by type' } | ForEach-Object { Write-Host $_ }

function Num([string]$line, [string]$key) {
    if ($line -match ([regex]::Escape($key) + '=([0-9.]+)')) { return [double]::Parse($Matches[1], $Inv) }
    return $null
}
function MedianOf($values) { $v = @($values | Where-Object { $_ -ne $null } | Sort-Object); if ($v.Count -eq 0) { return $null }; return $v[[int][Math]::Floor(($v.Count - 1) / 2)] }
$result = [ordered]@{
    clients = $Clients; preset = $Preset; world = $Size; seconds = $Seconds; botExit = $botExit
    serverTickMedianMs = MedianOf ($loaded | ForEach-Object { Num $_ 'median' })
    serverTickP95Ms = MedianOf ($loaded | ForEach-Object { Num $_ 'p95' })
    serverTickP99Ms = MedianOf ($loaded | ForEach-Object { Num $_ 'p99' })
    serverIdleTickMedianMs = MedianOf ($idle | ForEach-Object { Num $_ 'median' })
    serverOutPerGuestBps = MedianOf ($loaded | ForEach-Object { Num $_ 'avg' })
    serverFps = MedianOf ($loaded | ForEach-Object { Num $_ 'fps' })
    welcomeKB = MedianOf ($loaded | ForEach-Object { Num $_ 'welcome' })
    clientRecvAvgBps = Num $summary 'avg'
    clientPosesBps = Num ($summary -replace '.*poses/client ', '') 'avg'
    rttMedianMs = Num $summary 'median'
    serverLines = @($loaded); botSummary = $summary
}
$result | ConvertTo-Json -Depth 4 | Set-Content -Encoding UTF8 (Join-Path $RunDir 'mp_load.json')
Write-Host ([string]::Format($Inv, "== mp load: {0} clients, '{1}' world {2} m: server tick median {3} ms p95 {4} p99 {5} (idle {6}), out/guest {7} B/s, welcome {8} KB, client recv {9} B/s, rtt {10} ms",
    $Clients, $Preset, $Size, $result.serverTickMedianMs, $result.serverTickP95Ms, $result.serverTickP99Ms, $result.serverIdleTickMedianMs, $result.serverOutPerGuestBps, $result.welcomeKB, $result.clientRecvAvgBps, $result.rttMedianMs))
Write-Host "result -> $(Join-Path $RunDir 'mp_load.json')"
if ($botExit -ne 0 -or -not $summary) { exit 1 }
exit 0

<#
.SYNOPSIS
  Automated multiplayer test (docs/MULTIPLAYER.md, "Test").

.DESCRIPTION
  Scenario 1 (dedicated server): starts "--server" bound to 127.0.0.1 on a free UDP port (never on
  all interfaces, so Windows shows no firewall prompt) with temporary saves and settings, then
  headless clients with scripted roles (Main.MpTest):
    Anna (role a)   walks, fells the nearest tree, drops a stack
    Ben  (role b)   walks, tries a 120 m teleport (the server must correct it), picks up the pile
    "Anna" again    must be rejected (name taken)
    Ben  (rejoin)   joins again and must stand where he left, with the same inventory
  Scenario 2 (host): a game opens its world with --host (127.0.0.1) and Dora joins it.

  Checks that only depend on the network layer decide the exit code (0 = all passed). Checks that
  need the rules of GameAuthority (tree felled for both, pile appears/disappears for both) are
  listed separately under "needs rules" and do not change the exit code unless -Strict is given.

.PARAMETER Godot     Godot 4.7.2 .NET console executable.
.PARAMETER RunDir    Folder for logs, saves and settings (default: a new folder in %TEMP%).
.PARAMETER Windowed  Run the clients with a window instead of --headless.
.PARAMETER SkipHost  Only scenario 1.
.PARAMETER Strict    The "needs rules" checks also decide the exit code.
.PARAMETER PortBase  0 (default): every server gets a free UDP port from Windows. Above 0 (tools/test_parallel.ps1, 0.34):
                     the servers take the next free ports from this number on (about 12 per run), so parallel runs
                     never pick the same port. Port 8765 is always skipped.
.PARAMETER NetTimeoutMs  Above 0 (tools/test_parallel.ps1, 0.34): ENet peer timeout of every started game (environment
                     GW_NET_TIMEOUT_MS, src/Net/Transport/NetTimeouts.cs) instead of 12 s, so a game that stalls while it
                     loads under heavy machine load is not dropped.
.PARAMETER Connection  full (default): all connection checks. short: only what the -Only keys need. Keys with an own server start
                     neither Anna's server nor the host, keys only checked with Anna start no host, the second "Anna" and
                     Ben's rejoins are left out (unless a key needs them) and Anna leaves once Ben has gone.
.PARAMETER Only      Focused run: comma-separated feature keys (crafting, vitals, building, stations, levels,
                     machines, power, workers, village, research, jobs, food, fieldcare, forestry, mine, jump, mods, construction, tools, towncentre, orders, animals, ramp, combat, defense, foodstock, toolmaking, controls, upgrades, buildingui, joblogic, industry, caves, runes, heroskills, factions, events, intelligence, workerlevels, assets, scripts, admin, admin_web, seasons, diplomacy, interest, clan, farsim, military, walls, buildingwindows, waypoints, stocktabs, generator, pylon, clanevents; events also runs clanevents, minimap, troopstrike, cavalry, siege, raids, perks, conquest, ui34, iron, buildings34, buildings36, weapons, terrain35, windows36, projectiles, playtesth, syncfix, economy, workerai36, academy, portals, portals42, camview, widecam, sizes37, ways, caves38, hut38, smith38, smelt39, mine38, materials39, entrances39, marks39, sizes39, cavefight40, maptypes, economy40, ui40, ships40, shiptrade52, piles40, fisher40, heromove40, biomes, towns, doors, workorders, pings42, cavegate42, guard43, wall40, join42, ui42c, clan43, combat43, ident43, ages44, heroattack44, speed44, handcart45, brickworks45, leader45). Only these feature
                     steps run (plus connection, sync and log checks), the clients leave early. Agents test their
                     own feature this way; the full run (no -Only) is for the release.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\mp_test.ps1
#>
param(
    [string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe",
    [string]$RunDir = "",
    [switch]$Windowed,
    [switch]$SkipHost,
    [switch]$Strict,
    [string]$Only = '',
    [int]$PortBase = 0,
    [int]$NetTimeoutMs = 0,
    [ValidateSet('full', 'short')][string]$Connection = 'full'
)

$ErrorActionPreference = 'Stop'
$Project = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path $Godot)) { throw "Godot not found: $Godot" }
if (-not $RunDir) { $RunDir = Join-Path ([IO.Path]::GetTempPath()) ('gw_mptest_' + (Get-Date -Format 'yyyyMMdd_HHmmss')) }
New-Item -ItemType Directory -Force $RunDir | Out-Null
$RunDir = (Resolve-Path $RunDir).Path
Write-Host "run folder: $RunDir"

$script:Results = New-Object System.Collections.Generic.List[object]
$script:Procs = @{}
$Inv = [Globalization.CultureInfo]::InvariantCulture

# ---------------------------------------------------------------- helpers

$script:NextPort = $PortBase
$env:GW_TEST_MODS = '1' # 0.49: servers and clients load the example mod (switched off by default), group "mods"
if ($NetTimeoutMs -gt 0) { $env:GW_NET_TIMEOUT_MS = "$NetTimeoutMs" } # inherited by every Godot process started below
function Get-FreeUdpPort {
    while ($script:NextPort -gt 0 -and $script:NextPort -lt 65000) {
        $try = $script:NextPort; $script:NextPort++
        if ($try -eq 8765) { continue }
        try { $u = New-Object Net.Sockets.UdpClient (New-Object Net.IPEndPoint ([Net.IPAddress]::Loopback, $try)); $u.Close(); return $try } catch { }
    }
    $u = New-Object Net.Sockets.UdpClient (New-Object Net.IPEndPoint ([Net.IPAddress]::Loopback, 0))
    $port = $u.Client.LocalEndPoint.Port
    $u.Close()
    return $port
}

function Write-Settings([string]$name, [string]$playerName, [string]$playerId) {
    $path = Join-Path $RunDir "$name.settings.json"
    $json = '{ "playerName": "' + $playerName + '", "playerId": "' + $playerId + '", "limitFps": true, "fpsLimit": 30, "vSyncMode": 0, ' +
            '"masterVolume": 0, "musicVolume": 0, "autosaveMinutes": 5, "detailRange": 0, "shadows": false }'
    [IO.File]::WriteAllText($path, $json)
    return $path
}

function Quote([string]$a) { if ($a -match '\s') { return '"' + $a + '"' } return $a }

function Start-Game([string]$name, [string[]]$gameArgs, [switch]$Server) {
    $script:StartArgs[$name] = [pscustomobject]@{ Args = $gameArgs; Server = [bool]$Server } # Restart-Crashed
    # 0.49: every server its own config folder (server.json, identities.json, bans.json). By default it is the folder above the saves, here
    # the run folder: all servers shared one identities.json, and the Dora of the diplomacy test made the host's Dora a "known name"
    # whose window took her keys. Games that join the same server again still meet the same file.
    if (@($gameArgs -match '^--(server$|host=)').Count -and -not @($gameArgs -match '^--(config|data-dir)=').Count) {
        New-Item -ItemType Directory -Force (Join-Path $RunDir "$($name)_config") | Out-Null
        $gameArgs += "--config=$RunDir\$($name)_config\server.json"
    }
    $all = @()
    if ($Server -or -not $Windowed) { $all += '--headless' }
    $all += @('--audio-driver', 'Dummy', '--path', $Project, '--') + $gameArgs
    foreach ($a in $gameArgs) { if ($a -like '--stop-file=*') { Remove-Item -LiteralPath $a.Substring(12) -Force -ErrorAction SilentlyContinue } } # left by an earlier run it would end the server at once
    # --quit-after only ends a server whose script died: with slow games it must not end the test's server.
    $all = @($all | ForEach-Object { if ($_ -match '^--quit-after=(\d+)$') { "--quit-after=$([Math]::Max([int]$Matches[1], 7200))" } else { $_ } })
    $out = Join-Path $RunDir "$name.out"
    $err = Join-Path $RunDir "$name.err"
    $p = Start-Process -FilePath $Godot -ArgumentList (($all | ForEach-Object { Quote $_ }) -join ' ') `
        -RedirectStandardOutput $out -RedirectStandardError $err -PassThru -NoNewWindow
    $null = $p.Handle # keeps the exit code readable after the process ended (Windows PowerShell)
    $script:Procs[$name] = $p
    Write-Host ("{0:HH:mm:ss} started {1} (pid {2})" -f (Get-Date), $name, $p.Id)
    return $p
}

# 0.49: Godot itself sometimes crashes while it starts (0xC06D007F, only the engine's banner in the log). Such a game never
# ran a line of ours: it is named with its own line (START CRASH, again at the end) and started once more. Only in this case:
# not after its first own line ("[..."), not when it ended with 0 or was stopped by this script (-1), not a second time.
# Looks at every game, not only the one waited for (its partner would wait in vain). True when $name was started again.
$script:StartArgs = @{}
$script:StartCrash = @{} # game -> exit code of its first start
$script:StartSeen = @{}  # game -> the ended process already looked at
function Restart-Crashed([string]$name) {
    $again = $false
    foreach ($n in @($script:Procs.Keys)) {
        $p = $script:Procs[$n]
        if (-not $p.HasExited -or $script:StartSeen[$n] -eq $p) { continue }
        $script:StartSeen[$n] = $p
        $p.WaitForExit() # exit code
        if (@(0, -1) -contains $p.ExitCode -or -not $script:StartArgs[$n] -or $script:StartCrash[$n]) { continue }
        if (@((Update-Log $n).Lines.ToArray() -match '^\[').Count -gt 0) { continue }
        $script:StartCrash[$n] = '0x{0:X8}' -f $p.ExitCode
        Write-Host ("{0:HH:mm:ss} START CRASH {1}: the engine ended with {2} before the game's first line; starting it once more (log: {1}_startcrash.out)" -f (Get-Date), $n, $script:StartCrash[$n])
        foreach ($e in 'out', 'err') { Move-Item -Force -LiteralPath (Join-Path $RunDir "$n.$e") (Join-Path $RunDir "$($n)_startcrash.$e") -ErrorAction SilentlyContinue }
        Start-Game $n $script:StartArgs[$n].Args -Server:$script:StartArgs[$n].Server | Out-Null
        if ($n -eq $name) { $again = $true }
    }
    return $again
}

# What is known of a game's log and progress. New text is read from where the last read ended; a line still being written
# (no line end yet) waits for the next read, or half of "[mp] host open on port 1234: True" would count as a refusal.
$script:Logs = @{}
$script:Trouble = @{}   # game -> why it never got ready (never in its world, server never up)
$script:ReadNow = @{}   # games whose logs were read since the last check (Add-Result: which check needs which game)
$script:Samples = '^\[mp\] (self|seen|figure|time|village~) ' # written all the time: no sign that a step gets on
$script:ReadyLine = '^\[server\] ready|^\[mp\] (joined as|host open on port \d+: True)|^\[mp\] join failed'
$ReadyCap = 900   # s a game may take at most to get ready (start-up and loading; stalls of 180 s seen under full load)
$StallLimit = 180 # s without any sign of life while it gets ready
$StepStall = 90   # s without a new log line after a step's time is up

function Update-Log([string]$name) {
    $p = $script:Procs[$name]
    $log = $script:Logs[$name]
    if (-not $log -or $log.Proc -ne $p) { # first read, or started again under the same name
        $log = [pscustomobject]@{ Proc = $p; Pos = [long]0; Lines = (New-Object System.Collections.Generic.List[string]); Ready = $null; Alive = (Get-Date); Step = (Get-Date); Cpu = 0.0; Game = $null; Asked = (Get-Date) }
        $script:Logs[$name] = $log
        $script:Trouble.Remove($name)
    }
    $path = Join-Path $RunDir "$name.out"
    if (-not (Test-Path -LiteralPath $path)) { return $log }
    $over = -not $p -or $p.HasExited # asked before reading: then everything it wrote is in the file
    for ($try = 1; ; $try++) {
        try { $fs = [IO.File]::Open($path, 'Open', 'Read', 'ReadWrite, Delete'); break } # still being written: opened shared
        catch [IO.IOException] { if ($try -ge 20) { throw }; Start-Sleep -Milliseconds 100 } # a virus scanner holds it for a moment
    }
    try {
        $count = [int]($fs.Length - $log.Pos)
        if ($count -le 0) { return $log }
        $bytes = New-Object byte[] $count
        $null = $fs.Seek($log.Pos, 'Begin')
        $got = 0
        while ($got -lt $count) { $n = $fs.Read($bytes, $got, $count - $got); if ($n -le 0) { break }; $got += $n }
    } finally { $fs.Close() }
    $end = $got
    if (-not $over) { $end = [Array]::LastIndexOf($bytes, [byte]10, $got - 1) + 1 }
    if ($end -le 0) { return $log }
    $log.Pos += $end
    $new = [Text.Encoding]::UTF8.GetString($bytes, 0, $end) -split "`r?`n"
    if ($new[-1] -eq '') { $new = @($new | Select-Object -SkipLast 1) }
    $log.Lines.AddRange([string[]]@($new))
    $log.Alive = Get-Date
    if (@($new -notmatch $script:Samples).Count -gt 0) { $log.Step = Get-Date }
    if (-not $log.Ready -and @($new -match $script:ReadyLine).Count -gt 0) { $log.Ready = Get-Date }
    return $log
}

function Read-Log([string]$name) {
    $script:ReadNow[$name] = $true
    return (Update-Log $name).Lines.ToArray()
}

# The last lines of a game (output without the position samples, then errors), for a message.
function Get-LogEnd([string]$name) {
    $lines = @((Update-Log $name).Lines.ToArray() -notmatch $script:Samples | Where-Object { $_.Trim() } | Select-Object -Last 3)
    $err = Join-Path $RunDir "$name.err"
    if (Test-Path -LiteralPath $err) { $lines += @(Get-Content -Encoding UTF8 -LiteralPath $err | Where-Object { $_ -match '^(ERROR|SCRIPT ERROR|USER ERROR)|Exception|\[server\]' } | Select-Object -Last 2) }
    return ($lines | ForEach-Object { if ($_.Length -gt 160) { $_.Substring(0, 160) + '...' } else { $_ } }) -join ' / '
}

# CPU seconds of a game so far. Godot's console program only starts the real game: that child does the work.
function Get-GameCpu($log) {
    if (-not $log.Game) {
        $child = Get-CimInstance Win32_Process -Filter "ParentProcessId=$($log.Proc.Id)" -ErrorAction SilentlyContinue | Where-Object { $_.Name -like 'Godot*' } | Select-Object -First 1
        $log.Game = if ($child) { Get-Process -Id $child.ProcessId -ErrorAction SilentlyContinue } else { $log.Proc }
    }
    if (-not $log.Game) { return 0.0 }
    try { $log.Game.Refresh(); return $log.Game.TotalProcessorTime.TotalSeconds } catch { return 0.0 }
}

function Set-Trouble([string]$name, [string]$why) {
    $script:Trouble[$name] = "$why; last lines: $(Get-LogEnd $name)"
    Write-Host ("{0:HH:mm:ss} {1}: {2}" -f (Get-Date), $name, $script:Trouble[$name])
}

# Waits for a line ($pattern) or, without one, for the end of the game. $seconds count from the moment the game is ready
# (server up, in its world); getting ready ends on that, on the end of the process, when it shows no sign of life for
# $StallLimit s, or after $ReadyCap s. Once $seconds are over a game whose steps still get on (new log lines) may finish
# them, up to three times the time. A game that never got ready is stopped: it would only slow down the rest of the run.
# Returns the line, 'exit' (the process ended) or $null (given up).
function Wait-Game([string]$name, [string]$pattern, [int]$seconds) {
    $script:ReadNow[$name] = $true
    $p = $script:Procs[$name]
    if (-not $p) { return $null }
    $began = Get-Date
    $from = 0
    while ($true) {
        $over = $p.HasExited # before the read: a last line written in between is not missed
        if (Restart-Crashed $name) { $p = $script:Procs[$name]; $from = 0; $began = Get-Date; continue }
        $log = Update-Log $name
        if ($pattern -and $log.Lines.Count -gt $from) {
            $hit = @($log.Lines.GetRange($from, $log.Lines.Count - $from).ToArray() -match $pattern)
            if ($hit.Count -gt 0) { return $hit[0] }
            $from = $log.Lines.Count
        }
        if ($over) {
            $p.WaitForExit() # exit code
            if (-not $script:Trouble.ContainsKey($name)) {
                $refused = @($log.Lines.ToArray() -match '^\[mp\] join failed') | Select-Object -First 1
                if (-not $log.Ready -and $script:StartCrash[$name]) { Set-Trouble $name "crashed at its start ($($script:StartCrash[$name])) and ended again (exit $($p.ExitCode)) before it was ready" }
                elseif (-not $log.Ready) { Set-Trouble $name "ended (exit $($p.ExitCode)) before it was ready" }
                elseif ($refused -and $p.ExitCode -ne 0) { Set-Trouble $name "could not join ($refused)" }
                else { # 0.49: a broken connection (not a kick or a closed world) is the reason of every check without a line
                    $lost = @($log.Lines.ToArray() -match '^\[mp\] connection lost before the end of the test \(lost: ') | Select-Object -First 1
                    if ($lost) { Set-Trouble $name "lost its connection $($lost -replace '^.*? test ', '')"; $script:Lost[$name] = $true }
                }
            }
            return 'exit'
        }
        $now = Get-Date
        if (-not $log.Ready) {
            if (($now - $log.Asked).TotalSeconds -ge 10) {
                $log.Asked = $now
                $cpu = Get-GameCpu $log
                if ($cpu -ge $log.Cpu + 1) { $log.Cpu = $cpu; $log.Alive = $now }
            }
            $still = ($now - $log.Alive).TotalSeconds; $age = ($now - $p.StartTime).TotalSeconds
            if ($still -gt $StallLimit -or $age -gt $ReadyCap) {
                Set-Trouble $name ("not ready {0:0} s after its start ({1:0} s without a sign of life), stopped" -f $age, $still)
                Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
                $null = $p.WaitForExit(10000)
                return $null
            }
        } else {
            $since = if ($log.Ready -gt $began) { $log.Ready } else { $began }
            $used = ($now - $since).TotalSeconds
            if ($used -gt $seconds -and (($now - $log.Step).TotalSeconds -gt $StepStall -or $used -gt 3 * $seconds)) { return $null }
        }
        Start-Sleep -Milliseconds 500
    }
}

function Wait-Line([string]$name, [string]$pattern, [int]$seconds) {
    $hit = Wait-Game $name $pattern $seconds
    if ($hit -eq 'exit') { return $null }
    return $hit
}

function Wait-Exit([string]$name, [int]$seconds) {
    $p = $script:Procs[$name]
    if (-not $p) { return $false }
    $end = Wait-Game $name '' $seconds
    $p = $script:Procs[$name] # may have been started again
    if ($end -ne 'exit') {
        if (-not $p.HasExited) {
            Write-Host "$name did not finish within $seconds s and gets no further, stopping it; last lines: $(Get-LogEnd $name)"
            Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
            $null = $p.WaitForExit(10000)
        }
        return $false
    }
    Write-Host ("{0:HH:mm:ss} {1} finished (exit {2})" -f (Get-Date), $name, $p.ExitCode)
    return $true
}

function Stop-Games { foreach ($p in $script:Procs.Values) { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } } }
trap { Stop-Games; break } # an error in this script leaves no game running

$script:OnlyKeys = @($Only -split ',' | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ })
if ($script:OnlyKeys -contains 'building' -and $script:OnlyKeys -notcontains 'stations') { $script:OnlyKeys += 'stations' } # its checks read the stations
# crafting and vitals share one check group: selecting one runs both steps.
if (($script:OnlyKeys -contains 'crafting') -xor ($script:OnlyKeys -contains 'vitals')) { $script:OnlyKeys += @('crafting', 'vitals') | Where-Object { $script:OnlyKeys -notcontains $_ } }
# Feature check groups and the -Only keys that keep them (other groups: connection, sync, logs - always checked).
$script:GroupKeys = @{ 'crafting+vitals' = @('crafting', 'vitals'); 'building' = @('building', 'stations'); 'levels' = @('levels');
    'machines' = @('machines'); 'power' = @('power'); 'workers' = @('workers'); 'village' = @('village'); 'food' = @('food');
    'research' = @('research'); 'jobs' = @('jobs'); 'jump' = @('jump'); 'mods' = @('mods'); 'construction' = @('construction'); 'tools' = @('tools'); 'mine' = @('mine'); 'towncentre' = @('towncentre'); 'forestry' = @('forestry'); 'fieldcare' = @('fieldcare'); 'orders' = @('orders'); 'animals' = @('animals'); 'ramp' = @('ramp'); 'combat' = @('combat'); 'defense' = @('defense'); 'foodstock' = @('foodstock'); 'toolmaking' = @('toolmaking'); 'controls' = @('controls'); 'upgrades' = @('upgrades'); 'buildingui' = @('buildingui'); 'joblogic' = @('joblogic'); 'industry' = @('industry'); 'caves' = @('caves'); 'runes' = @('runes'); 'heroskills' = @('heroskills'); 'factions' = @('factions'); 'events' = @('events'); 'intelligence' = @('intelligence'); 'workerlevels' = @('workerlevels'); 'assets' = @('assets'); 'scripts' = @('scripts'); 'admin' = @('admin'); 'admin_web' = @('admin_web'); 'seasons' = @('seasons'); 'diplomacy' = @('diplomacy'); 'interest' = @('interest'); 'clan' = @('clan'); 'clan43' = @('clan43'); 'farsim' = @('farsim'); 'military' = @('military'); 'walls' = @('walls'); 'buildingwindows' = @('buildingwindows'); 'waypoints' = @('waypoints'); 'stocktabs' = @('stocktabs'); 'generator' = @('generator'); 'pylon' = @('pylon'); 'clanevents' = @('events', 'clanevents'); 'minimap' = @('minimap'); 'troopstrike' = @('troopstrike'); 'cavalry' = @('cavalry'); 'siege' = @('siege'); 'raids' = @('raids'); 'perks' = @('perks'); 'conquest' = @('conquest'); 'ui34' = @('ui34'); 'iron' = @('iron'); 'buildings34' = @('buildings34'); 'buildings36' = @('buildings36'); 'weapons' = @('weapons'); 'terrain35' = @('terrain35'); 'windows36' = @('windows36'); 'projectiles' = @('projectiles'); 'playtesth' = @('playtesth'); 'syncfix' = @('syncfix'); 'economy' = @('economy'); 'workerai36' = @('workerai36'); 'academy' = @('academy'); 'portals' = @('portals'); 'portals42' = @('portals42'); 'camview' = @('camview'); 'widecam' = @('widecam'); 'sizes37' = @('sizes37'); 'ways' = @('ways'); 'caves38' = @('caves38'); 'hut38' = @('hut38'); 'smith38' = @('smith38'); 'smelt39' = @('smelt39'); 'mine38' = @('mine38'); 'materials39' = @('materials39'); 'entrances39' = @('entrances39'); 'marks39' = @('marks39'); 'sizes39' = @('sizes39'); 'cavefight40' = @('cavefight40'); 'maptypes' = @('maptypes'); 'economy40' = @('economy40'); 'ui40' = @('ui40'); 'ships40' = @('ships40'); 'piles40' = @('piles40'); 'fisher40' = @('fisher40'); 'wall40' = @('wall40'); 'heromove40' = @('heromove40'); 'biomes' = @('biomes'); 'towns' = @('towns'); 'doors' = @('doors'); 'workorders' = @('workorders'); 'pings42' = @('pings42'); 'cavegate42' = @('cavegate42'); 'ui42c' = @('ui42c'); 'join42' = @('join42'); 'guard43' = @('guard43'); 'ident43' = @('ident43'); 'combat43' = @('combat43'); 'combat49' = @('combat49'); 'balance49' = @('balance49'); 'heroattack44' = @('heroattack44')
    'ages44' = @('ages44'); 'look49' = @('look49'); 'speed44' = @('speed44'); 'oremap45' = @('oremap45'); 'handcart45' = @('handcart45'); 'leader45' = @('leader45'); 'housing45' = @('housing45'); 'brickworks45' = @('brickworks45'); 'castle45' = @('castle45'); 'housing46' = @('housing46'); 'drill46' = @('drill46'); 'power46' = @('power46'); 'factory46' = @('factory46'); 'military46' = @('military46'); 'wonder46' = @('wonder46'); 'drones46' = @('drones46'); 'ai47' = @('ai47'); 'ai47rel' = @('ai47rel'); 'windows49' = @('windows49'); 'units49' = @('units49'); 'rights49' = @('rights49'); 'caves49' = @('caves49'); 'crossbow52' = @('crossbow52'); 'shiptrade52' = @('shiptrade52') }
# 0.46: a key nobody knows ran nothing and still said "ALLES OK".
$script:KnownKeys = @($script:GroupKeys.Values | ForEach-Object { $_ } | Select-Object -Unique)
$script:BadKeys = @($script:OnlyKeys | Where-Object { $script:KnownKeys -notcontains $_ })
if ($script:BadKeys.Count) { throw "unknown key(s) in -Only: $($script:BadKeys -join ', ')" }
$script:MpOnlyArg = if ($script:OnlyKeys.Count -gt 0) { @("--mp-only=$($script:OnlyKeys -join ',')") } else { @() }

# -Connection short: which of the two shared worlds (Anna's server, the host with Dora) the selected keys need. A key in
# neither list needs both. Add-Result checks the lists in every run that has these worlds.
$script:OwnWorldKeys = @('assets', 'admin', 'admin_web', 'diplomacy', 'clan', 'clan43', 'military', 'waypoints', 'clanevents', 'minimap',
    'cavalry', 'siege', 'raids', 'conquest', 'marks39', 'maptypes', 'ships40', 'shiptrade52', 'biomes', 'towns', 'pings42', 'cavegate42',
    'join42', 'guard43', 'ident43', 'combat43', 'combat49', 'balance49', 'heroattack44', 'speed44', 'oremap45',
    'handcart45', 'leader45', 'housing45', 'castle45', 'housing46', 'drill46', 'military46', 'wonder46', 'drones46',
    'ai47', 'ai47rel', 'windows49', 'units49', 'rights49', 'caves49')
$script:ServerOnlyKeys = @('jump', 'mods', 'interest', 'farsim', 'troopstrike', 'perks', 'buildings34', 'buildings36', 'terrain35', 'windows36',
    'projectiles', 'playtesth', 'workerai36', 'academy', 'portals42', 'camview', 'widecam', 'sizes37', 'hut38',
    'smith38', 'smelt39', 'mine38', 'entrances39', 'sizes39', 'economy40', 'ui40', 'piles40', 'fisher40', 'heromove40',
    'doors', 'ui42c', 'ages44', 'look49', 'brickworks45', 'power46', 'factory46')
$script:Short = $Connection -eq 'short'
$sharedKeys = @(if ($script:OnlyKeys.Count) { $script:OnlyKeys } else { $script:KnownKeys }) | Where-Object { $script:OwnWorldKeys -notcontains $_ }
$script:RunServer = -not $script:Short -or @($sharedKeys).Count -gt 0
$script:RunHost = -not $script:Short -or @($sharedKeys | Where-Object { $script:ServerOnlyKeys -notcontains $_ }).Count -gt 0
# Ben's later games are also witnesses of what Anna builds meanwhile (fisher40, smelt39, economy40) and check his vitals.
$script:RunRejoin = -not $script:Short -or @($sharedKeys | Where-Object { @('crafting', 'vitals', 'fisher40', 'smelt39', 'economy40') -contains $_ }).Count -gt 0
$script:SharedWorld = '' # 'server' or 'host' while their checks are made
$script:WrongList = @{}

# A failed check that needs a game which never got ready (Wait-Game) did not run. The first one says what happened to that
# game; the others are listed as "not run" with the reason, one line per group. All of them count as failed.
$script:ReadLast = @()
$script:Told = @{}
$script:Lost = @{} # games whose connection broke: checks that still got their line keep it, with the reason
$script:NotRun = New-Object System.Collections.Generic.List[object]
function Get-Blocker {
    $bad = @($script:ReadLast | Where-Object { $script:Trouble.ContainsKey($_) })
    if ($bad.Count) { return ($bad | Sort-Object { [bool]$script:Told[$_] } | Select-Object -First 1) }
    $missing = @($script:ReadLast | Where-Object { -not $script:Procs[$_] })
    if ($missing.Count -and $missing.Count -eq $script:ReadLast.Count) { return $missing[0] } # never started: something before it failed
    return $null
}

function Add-Result([string]$group, [string]$name, [bool]$ok, [string]$detail) {
    if ($script:ReadNow.Count) { $script:ReadLast = @($script:ReadNow.Keys); $script:ReadNow = @{} }
    if ($script:SharedWorld -and $script:GroupKeys.ContainsKey($group) -and -not $script:WrongList[$group]) {
        $wrong = @($script:GroupKeys[$group] | Where-Object { $script:OwnWorldKeys -contains $_ -or ($script:SharedWorld -eq 'host' -and $script:ServerOnlyKeys -contains $_) })
        if ($wrong.Count -eq $script:GroupKeys[$group].Count) {
            $script:WrongList[$group] = $true
            $script:Results.Add([pscustomobject]@{ Group = 'connection'; Name = "'$group' is checked in the shared world '$($script:SharedWorld)'"; Ok = $false; Detail = 'take it out of $OwnWorldKeys / $ServerOnlyKeys (-Connection short would skip these checks)'; NotRun = $false })
        }
    }
    if ($script:OnlyKeys.Count -gt 0 -and $script:GroupKeys.ContainsKey($group) -and -not ($script:GroupKeys[$group] | Where-Object { $script:OnlyKeys -contains $_ })) { return }
    if (-not $ok) {
        $who = Get-Blocker
        if ($who -and $script:Lost[$who] -and "$detail" -match 'ok=False') { # the step still wrote its line, perhaps because the server no longer answered
            $detail = "$detail | $who $($script:Trouble[$who] -replace '; last lines: .*$', '')"
            $who = $null
        }
        if ($who -and ($script:Told[$who] -or -not $script:Trouble[$who])) {
            $why = if ($script:Trouble[$who]) { "$who $($script:Trouble[$who])" } else { "$who was not started" }
            $script:NotRun.Add([pscustomobject]@{ Group = $group; Why = $why })
            $script:Results.Add([pscustomobject]@{ Group = $group; Name = $name; Ok = $false; Detail = "not run because $why"; NotRun = $true })
            return
        }
        if ($who) { $script:Told[$who] = $true; $detail = "$who $($script:Trouble[$who]) $detail" }
    }
    $script:Results.Add([pscustomobject]@{ Group = $group; Name = $name; Ok = $ok; Detail = $detail; NotRun = $false })
}

function Get-Samples([string]$name, [string]$kind) {
    $list = New-Object System.Collections.Generic.List[object]
    foreach ($line in Read-Log $name) {
        # 0.37: T = the server's simulation tick the process last saw (tick=), not the wall clock (t=)
        if ($kind -eq 'self' -and $line -match '^\[mp\] self t=\d+ tick=(\d+) x=(\S+) z=(\S+)') {
            $list.Add([pscustomobject]@{ T = [long]$Matches[1]; X = [double]::Parse($Matches[2], $Inv); Z = [double]::Parse($Matches[3], $Inv); Name = '' })
        } elseif ($kind -eq 'seen' -and $line -match '^\[mp\] seen t=\d+ tick=(\d+) id=(\d+) x=(\S+) z=(\S+) n=(\d+) name=(.+)$') {
            $list.Add([pscustomobject]@{ T = [long]$Matches[1]; X = [double]::Parse($Matches[3], $Inv); Z = [double]::Parse($Matches[4], $Inv); Name = $Matches[6].Trim() })
        } elseif ($kind -eq 'figure' -and $line -match '^\[mp\] figure t=\d+ tick=(\d+) id=(\d+) x=(\S+) z=(\S+) visible=True name=(.+)$') {
            $list.Add([pscustomobject]@{ T = [long]$Matches[1]; X = [double]::Parse($Matches[3], $Inv); Z = [double]::Parse($Matches[4], $Inv); Name = $Matches[5].Trim() })
        }
    }
    return $list
}

# Did $viewer see $mover where $mover really was? Compares the viewer's last received state ('seen')
# or the drawn figure ('figure', WorldView.Remotes) with the mover's own position at the same
# server simulation tick (0.37: tick= of both lines, the tick each process last received; both log 4 times a second).
# A sample pairs with the mover's sample nearest in ticks, at most 6 ticks apart (200 ms of game time).
function Test-Seen([string]$group, [string]$viewer, [string]$mover, [string]$moverName, [string]$kind = 'seen') {
    $what = if ($kind -eq 'figure') { "$viewer shows the figure of $moverName where it is" } else { "$viewer receives where $moverName moves" }
    $seen = @(Get-Samples $viewer $kind | Where-Object { $_.Name -eq $moverName })
    $self = @(Get-Samples $mover 'self')
    if ($seen.Count -lt 8 -or $self.Count -lt 8) {
        Add-Result $group $what $false "too few samples ($kind $($seen.Count), self $($self.Count))"
        return
    }
    $xs = $seen | ForEach-Object { $_.X }; $zs = $seen | ForEach-Object { $_.Z }
    $range = [Math]::Max((($xs | Measure-Object -Maximum).Maximum - ($xs | Measure-Object -Minimum).Minimum),
                         (($zs | Measure-Object -Maximum).Maximum - ($zs | Measure-Object -Minimum).Minimum))
    $matched = 0; $close = 0; $worst = 0.0
    $j = 0; $k = 0
    # 0.20 interest management: players outside the viewer's area (beyond ~1 km) are sent once a second only (map),
    # so only samples while the mover is near the viewer count.
    $vself = @(Get-Samples $viewer 'self')
    foreach ($s in $seen) {
        while ($j -lt $self.Count - 1 -and [Math]::Abs($self[$j + 1].T - $s.T) -le [Math]::Abs($self[$j].T - $s.T)) { $j++ }
        $o = $self[$j]
        if ([Math]::Abs($o.T - $s.T) -gt 6) { continue } # 0.37: ticks (30 a second), was 200 ms of wall time
        if ($vself.Count -gt 0) {
            while ($k -lt $vself.Count - 1 -and [Math]::Abs($vself[$k + 1].T - $s.T) -le [Math]::Abs($vself[$k].T - $s.T)) { $k++ }
            $v = $vself[$k]
            if ([Math]::Sqrt(($v.X - $o.X) * ($v.X - $o.X) + ($v.Z - $o.Z) * ($v.Z - $o.Z)) -gt 900) { continue }
        }
        $matched++
        $d = [Math]::Sqrt(($o.X - $s.X) * ($o.X - $s.X) + ($o.Z - $s.Z) * ($o.Z - $s.Z))
        if ($d -le 2.5) { $close++ }
        if ($d -gt $worst) { $worst = $d }
    }
    $share = if ($matched -gt 0) { $close / $matched } else { 0 }
    $ok = ($matched -ge 8) -and ($share -ge 0.8) -and ($range -ge 5)
    Add-Result $group $what $ok ("{0} samples, {1:P0} within 2.5 m of the real position (worst {2:0.0} m), moved {3:0.0} m" -f $matched, $share, $worst, $range)
}

function Get-Line([string]$name, [string]$pattern) { return (@(Read-Log $name) -match $pattern | Select-Object -Last 1) }
# Stockpile text without the wood count: worker units keep delivering wood while the clients compare (0.11).
function Strip-Gathered([string]$t) { return ($t -replace 'item\.wood=\d+ ?', '').Trim() }
function Get-FirstLine([string]$name, [string]$pattern) { return (@(Read-Log $name) -match $pattern | Select-Object -First 1) }

# Crafting, eating and drinking of one client (log lines of Main.MpCrafting / Main.MpVitals). Returns its drink line.
function Test-CraftVitals([string]$group, [string]$name, [string]$label) {
    $craft = Get-Line $name '^\[mp\] craft done:'
    Add-Result $group "$label crafts an item through the server's rules" ([bool]("$craft" -match 'ok=True')) "$craft"
    $decay = Get-Line $name '^\[mp\] vitals decay:'
    $decayOk = $false
    if ($decay -match 'food (\S+) -> (\S+), water (\S+) -> (\S+)') {
        $decayOk = ([double]::Parse($Matches[2], $Inv) -lt [double]::Parse($Matches[1], $Inv)) -and ([double]::Parse($Matches[4], $Inv) -lt [double]::Parse($Matches[3], $Inv))
    }
    Add-Result $group "$label sees food and water fall (server values)" $decayOk "$decay"
    $eat = Get-Line $name '^\[mp\] eat:'
    Add-Result $group "$label eats and food rises" ([bool]("$eat" -match 'ok=True')) "$eat"
    $drink = Get-Line $name '^\[mp\] drink:'
    Add-Result $group "$label drinks from water through the rules" ([bool]("$drink" -match 'ok=True')) "$drink" # 0.49: every client itself, not only one of two
    return $drink
}

# Building, stations and storage of one client (log lines of Main.MpBuilding / Main.MpStations).
# $observer: another game that must see the client's (still standing) building with chest content, live
# (building+/building~) or in the snapshot when it joins later (building=). Empty = skip that check.
function Test-BuildStations([string]$group, [string]$name, [string]$label, [string]$observer, [string]$observerLabel) {
    $placed = Get-Line $name '^\[mp\] build placed:'
    Add-Result $group "$label places a building through the server's rules (cost taken)" ([bool]("$placed" -match 'ok=True')) "$placed"
    $blocked = Get-Line $name '^\[mp\] build blocked:'
    Add-Result $group "$label cannot build on an invalid spot" ([bool]("$blocked" -match 'ok=True')) "$blocked"
    $removed = Get-Line $name '^\[mp\] build removed:'
    Add-Result $group "$label tears a building down (refund)" ([bool]("$removed" -match 'ok=True')) "$removed"
    $station = Get-Line $name '^\[mp\] station craft:'
    Add-Result $group "$label orders at a workbench (window), takes part of the output" ([bool]("$station" -match 'ok=True')) "$station"
    if ($observer -and "$station" -match 'station #(\d+) ') {
        $sid = $Matches[1]
        $sseen = Get-Line $observer "^\[mp\] station[~=] #$sid .*output=.*planks"
        Add-Result $group "$observerLabel sees the planks in the output of ${label}'s workbench" ([bool]$sseen) "$sseen"
    } elseif ($observer) { Add-Result $group "$observerLabel sees the planks in the output of ${label}'s workbench" $false "no station line: $station" }
    $storage = Get-Line $name '^\[mp\] storage:'
    Add-Result $group "$label puts items into a chest and takes some back" ([bool]("$storage" -match 'ok=True')) "$storage"
    if ($observer -and "$placed" -match 'placed: #(\d+)') {
        $bid = $Matches[1]
        $seen = Get-Line $observer "^\[mp\] building[+=] #$bid "
        $changed = Get-Line $observer "^\[mp\] building[~=] #$bid .*storage=\S"
        Add-Result $group "$observerLabel sees ${label}'s building and chest content" ([bool]$seen -and [bool]$changed) "$seen | $changed"
    } elseif ($observer) { Add-Result $group "$observerLabel sees ${label}'s building and chest content" $false 'no placed line' }
}

# World time and weather (stage 29): lines "[mp] time: ..." of Main.ClockLine. The client's last line is
# compared with the authority's line closest in game time (server: every 10 s with --log-time, host: with
# --mp-test), extrapolated by the clock rate. Weather is compared when both lie in the same weather slot.
function Get-ClockSamples([string]$name) {
    $re = '^\[mp\] time: day=(\d+) (\d\d:\d\d) weather=(\S+) h=(\S+) now=(\S+) rate=(\S+) slot=(-?\d+)'
    return @(Read-Log $name | Where-Object { $_ -match $re } | ForEach-Object {
        # 0.33: "forced=" (debug/event weather, '-' = schedule): weather is compared only between lines of the same source
        $forced = if ($_ -match ' forced=(\S+)') { $Matches[1] } else { '-' }
        if ($_ -match $re) {
            [pscustomobject]@{ Line = $_; Weather = $Matches[3]; H = [double]::Parse($Matches[4], $Inv); Now = [double]::Parse($Matches[5], $Inv)
                Rate = [double]::Parse($Matches[6], $Inv); Slot = [long]$Matches[7]; Forced = $forced }
        } })
}

function Test-Clock([string]$group, [string]$client, [string]$label, [string]$ref) {
    $c = Get-ClockSamples $client | Select-Object -Last 1
    $refs = Get-ClockSamples $ref
    $ok = $false
    $detail = "client: $($c.Line) | $($refs.Count) reference lines"
    if ($c -and $refs.Count -gt 0) {
        $r = $refs | Sort-Object { [Math]::Abs($_.Now - $c.Now) } | Select-Object -First 1
        # 0.20: the seasons step jumps the clock for a few seconds (winter, then back); an authority line taken inside
        # that window cannot be compared. Of the reference lines within 15 s use the one that fits best.
        $near = @($refs | Where-Object { [Math]::Abs($_.Now - $c.Now) -le 15 })
        if ($near.Count -gt 1) { $r = $near | Sort-Object { [Math]::Abs($c.H - ($_.H + ($c.Now - $_.Now) * $_.Rate)) } | Select-Object -First 1 }
        $expected = $r.H + ($c.Now - $r.Now) * $r.Rate
        $diffMin = [Math]::Abs($c.H - $expected) * 60
        # 0.33: the weather target (schedule slot or forced weather) is compared only when both lines have the same
        # source: same slot and the same forced weather (a debug/event weather set or cleared between the two lines
        # made this flaky). The seen weather ("shown=", staged during a ramp) is not compared: it moves with real time.
        # The weather may also change inside a slot: the client's weather must match one of the authority's lines of the
        # same slot and forced weather within 20 s, not only the nearest.
        $sameSlot = ($c.Slot -eq $r.Slot) -and ($c.Forced -eq $r.Forced)
        $slotRefs = @($refs | Where-Object { $_.Slot -eq $c.Slot -and $_.Forced -eq $c.Forced -and [Math]::Abs($_.Now - $c.Now) -le 20 })
        $weatherOk = (-not $sameSlot) -or ($c.Weather -eq $r.Weather) -or (@($slotRefs | Where-Object { $_.Weather -eq $c.Weather }).Count -gt 0)
        $ok = ($diffMin -lt 5) -and $weatherOk
        $note = if ($c.Slot -ne $r.Slot) { ' (other weather slot, not compared)' } elseif (-not $sameSlot) { " (forced weather $($c.Forced)/$($r.Forced), not compared)" } elseif ($c.Weather -ne $r.Weather -and $weatherOk) { ' (matches another authority line of the slot)' } else { '' }
        $detail = ("{0:0.0} game min apart, weather {1}/{2}{3} | client: {4} | authority: {5}" -f $diffMin, $c.Weather, $r.Weather, $note, $c.Line, $r.Line)
    }
    Add-Result $group "${label}: world time and weather match the authority" $ok $detail
}

# Village (0.11, Main.MpVillage / MpWatchVillage): the world starts with a town centre; the client deposits into
# the shared stockpile and finishes a storehouse site by hero work; the observer sees the stockpile and the site.
function Test-Village([string]$name, [string]$label, [string]$observer, [string]$observerLabel) {
    $tc = Get-FirstLine $name '^\[mp\] building= #\d+ building\.town_center '
    $vj = Get-FirstLine $name '^\[mp\] village= team=1 '
    Add-Result 'village' "$label finds a town centre and the start stock at join" ([bool]$tc -and ("$vj" -match 'village\.food=\d+')) "$tc | $vj"
    $v = Get-Line $name '^\[mp\] village: '
    Add-Result 'village' "$label deposits into the stockpile and finishes a storehouse site by hero work" ([bool]("$v" -match 'ok=True')) "$v"
    # Last stockpile state the client saw (later 0.13 steps still change it after village-final).
    $final = Get-Line $name '^\[mp\] village(~|-final) team='
    $fin = if ("$final" -match 'village(?:~|-final) (.*)$') { $Matches[1] } else { '-' }
    if ($observer -and "$v" -match 'site #(\d+) ') {
        $sid = $Matches[1]
        $seenSite = Get-FirstLine $observer "^\[mp\] site[+=] #$sid building\.storehouse"
        $seenProgress = @(Read-Log $observer | Where-Object { $_ -match "^\[mp\] site~ #$sid .*progress=0\.(\d+)" -and [int]$Matches[1] -gt 0 }).Count
        $seenDone = Get-Line $observer "^\[mp\] site-done #$sid "
        Add-Result 'village' "$observerLabel sees ${label}'s site, its progress and the finished storehouse" ([bool]$seenSite -and $seenProgress -gt 0 -and [bool]$seenDone) "$seenSite | progress lines $seenProgress | $seenDone"
    } elseif ($observer) { Add-Result 'village' "$observerLabel sees ${label}'s site, its progress and the finished storehouse" $false "no site: $v" }
    return $fin
}

# Food (0.12, Main.MpFood / MpWatchFood): the client builds a field; "Nahrung" on, the job board employs a worker who sows it, the growth
# is sped up and the harvest puts grain into the field's storage; the observer sees the stages and the grain.
function Test-Food([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$GrainOnly) {
    $f = Get-Line $name '^\[mp\] food: '
    Add-Result 'food' "$label builds a field that is sown, ripens and gives grain" ([bool]("$f" -match 'ok=True')) "$f"
    if (-not $observer) { return }
    if ("$f" -match 'field #(\d+) ') {
        $fid = $Matches[1]
        $grown = Get-FirstLine $observer "^\[mp\] food[=~] #$fid building\.field stage=[1-4] "
        $grain = Get-FirstLine $observer "^\[mp\] food[=~] #$fid building\.field stage=\d grain=[1-9]"
        if ($GrainOnly -and -not $grain) {
            # 0.15: in the full run later steps (mill, transport) carry the grain on before the late joiner arrives:
            # then his snapshot shows the field and the grain stored in another building (mill, coop).
            $fl = Get-FirstLine $observer "^\[mp\] food= #$fid building\.field stage=\d"
            $moved = Get-FirstLine $observer '^\[mp\] building= #\d+ building\.(mill|coop|storehouse) .* storage=.*grain'
            # fix 0.37: or the carriers (transport, step orders) already brought it to the stockpile (the snapshot's village line).
            if (-not $moved) { $moved = Get-FirstLine $observer '^\[mp\] village= team=1 .*item\.grain=[1-9]' }
            if ($fl -and $moved) { $grain = "$fl (grain carried on: $moved)" }
        }
        Add-Result 'food' "$observerLabel sees ${label}'s field grow and its grain" (($GrainOnly -or [bool]$grown) -and [bool]$grain) "$grown | $grain"
        if (-not $GrainOnly) {
            $prio = Get-Line $observer '^\[mp\] jobs-config team=1 .*food=5'
            Add-Result 'food' "$observerLabel sees ${label}'s ""Nahrung"" priority that employed the farmer" ([bool]$prio -and "$f" -match 'employed=True') "$prio"
        }
    } else { Add-Result 'food' "$observerLabel sees ${label}'s field grow and its grain" $false "no field: $f" }
}

# Construction (0.13, Main.MpConstruction / MpWatchConstruction): a click-placed site is built by the hero by himself,
# a workplace refuses items, nearby idle workers start on a new site at once; the observer sees the site's bar and its end.
function Test-Construction([string]$name, [string]$label, [string]$observer, [string]$observerLabel) {
    $c = Get-Line $name '^\[mp\] construction: '
    Add-Result 'construction' "$label places a storehouse with a click and the hero builds it by himself" ([bool]("$c" -match 'ok=True')) "$c"
    $r = Get-Line $name '^\[mp\] construction-refuse: '
    Add-Result 'construction' "$label cannot put items into a field (refused by the authority)" ([bool]("$r" -match 'ok=True')) "$r"
    $w = Get-Line $name '^\[mp\] construction-workers: '
    Add-Result 'construction' "$label's nearby idle workers start on a new site at once" ([bool]("$w" -match 'ok=True')) "$w"
    if (-not $observer) { return }
    if ("$c" -match 'site #(\d+) ') {
        $sid = $Matches[1]
        $bars = @(Read-Log $observer | Where-Object { $_ -match "^\[mp\] sitebar #$sid .*value=0\.(\d+)" -and [int]$Matches[1] -gt 0 })
        $done = Get-Line $observer "^\[mp\] sitebar-done #$sid .*bar=gone"
        Add-Result 'construction' "$observerLabel sees the progress bar over ${label}'s site rise and vanish when finished" ($bars.Count -gt 0 -and [bool]$done) "bar lines $($bars.Count): $($bars | Select-Object -Last 1) | $done"
    } else { Add-Result 'construction' "$observerLabel sees the progress bar over ${label}'s site rise and vanish when finished" $false "no site: $c" }
}

# Orders (0.13, Main.MpOrders): a storehouse clicked beyond the reach is placed only after the hero walked there, the hero
# works at a field himself, a worker sent to the field is employed at once. The observer sees the site appear and the hero's
# work (HeroWorkEvent: "[mp] herowork net=<n> building=#<id> working=True busy=True").
function Test-Orders([string]$name, [string]$label, [string[]]$observers, [string]$observerLabel, [switch]$SeesStop, [switch]$JoinedLater) {
    $pl = Get-Line $name '^\[mp\] orders-place: '
    Add-Result 'orders' "$label clicks a storehouse beyond the reach: the hero walks there, it is placed only on arrival and he builds it" ([bool]("$pl" -match 'ok=True')) "$pl"
    $h = Get-Line $name '^\[mp\] orders-hero: '
    Add-Result 'orders' "$label's hero works at a field himself (sows it); walking away ends it" ([bool]("$h" -match 'ok=True')) "$h"
    $w = Get-Line $name '^\[mp\] orders-worker: '
    Add-Result 'orders' "$label's worker sent to the field is employed at once" ([bool]("$w" -match 'ok=True')) "$w"
    if (-not $observers) { return }
    if ("$pl" -match 'site #(\d+) ') {
        $sid = $Matches[1]
        # A later joiner gets the site with the snapshot ("building="), a connected observer sees it appear ("building+").
        $pat = if ($JoinedLater) { "^\[mp\] building= #$sid " } else { "^\[mp\] building\+ #$sid " }
        $seen = $observers | ForEach-Object { Get-Line $_ $pat } | Where-Object { $_ } | Select-Object -First 1
        Add-Result 'orders' "$observerLabel sees ${label}'s far site$(if ($JoinedLater) { ' (snapshot)' } else { ' appear (after the walk)' })" ([bool]$seen) "$seen"
        if ($JoinedLater) { return }
    } else { Add-Result 'orders' "$observerLabel sees ${label}'s far site appear (after the walk)" $false "no site: $pl" }
    if ("$h" -match 'field #(\d+) net=(\d+) ') {
        $fid = $Matches[1]; $nid = $Matches[2]
        $on = $observers | ForEach-Object { Get-Line $_ "^\[mp\] herowork net=$nid building=#$fid working=True busy=True" } | Where-Object { $_ } | Select-Object -First 1
        $off = $observers | ForEach-Object { Get-Line $_ "^\[mp\] herowork net=$nid building=#$fid working=False" } | Where-Object { $_ } | Select-Object -First 1
        Add-Result 'orders' "$observerLabel sees ${label}'s hero working at the field" ([bool]$on) "$on"
        # 0.13: the work bar with the activity stands above the field on the observer's side too (BuildingViewHeroBars.cs).
        $bar = $observers | ForEach-Object { Get-Line $_ "^\[mp\] herobar net=$nid building=#$fid shown=True text='Feld bestellen" } | Where-Object { $_ } | Select-Object -First 1
        Add-Result 'orders' "$observerLabel sees the work bar above the field while ${label}'s hero works" ([bool]$bar) "$bar"
        # Only an observer that stays connected until the end (the host) must also see him stop.
        if ($SeesStop) { Add-Result 'orders' "$observerLabel sees ${label}'s hero stop working when he walks away" ([bool]$off) "$off" }
    } else { Add-Result 'orders' "$observerLabel sees ${label}'s hero working at the field" $false "no hero line: $h" }
}

# Controls (0.15, Main.MpControls): in the hero mode (no free camera) $name selects two own workers with a box and
# right-clicks the ground: the authority moves them there, the hero stays. If the next age can be started, its advance
# shows in the banner below the resource bar with the mirrored progress moving between the network updates, then it is
# cancelled again.
function Test-Controls([string]$name, [string]$label) {
    $o = Get-Line $name '^\[mp\] controls-orders: '
    Add-Result 'controls' "$label orders selected workers by right click in the hero mode (the hero stays)" ([bool]("$o" -match 'ok=True')) "$o"
    $a = Get-Line $name '^\[mp\] controls-age: '
    Add-Result 'controls' "$label sees a running age advance below the resource bar (progress moves smoothly, time left)" ([bool]("$a" -match 'ok=True')) "$a"
}

# Mine (0.13, Main.MpMine / MpWatchMine): the client builds a mine at rocks; "Stein" on, the job board employs workers who go
# Enemies and combat (0.14, Main.MpCombat / MpWatchCombat): $name kills a debug wolf with the hero (HitEnemyCommand,
# damage and death by the authority) and leaves a bandit. The observer sees the wolf arrive, its health drop and
# its death; an observer joining later (-JoinedLater) sees the bandit with the snapshot instead.
function Test-Combat([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater) {
    $arr = Get-Line $name '^\[mp\] combat: wolf #(\d+) arrived'
    $kill = Get-Line $name '^\[mp\] combat: hero killed'
    Add-Result 'combat' "$label sees a wolf appear next to the hero" ([bool]("$arr" -match 'ok=True')) "$arr"
    Add-Result 'combat' "$label's hero fights the wolf until it dies (hits through the authority)" ([bool]("$kill" -match 'ok=True')) "$kill"
    $strike = Get-Line $name '^\[mp\] combat: strike timing'
    Add-Result 'combat' "$label's hero is bitten one wind-up after each bite starts (0.32 combat timing, UnitStrikeEvent)" ([bool]("$strike" -match 'ok=True')) "$strike"
    $def = Get-Line $name '^\[mp\] combat: hero defeated'
    Add-Result 'combat' "$label's hero is defeated by a pack and stands again at the town centre (the server takes the new position)" ([bool]("$def" -match 'ok=True')) "$def"
    $band = Get-Line $name '^\[mp\] combat: bandit #(\d+) left'
    $bid = if ("$band" -match 'bandit #(\d+) left') { $Matches[1] } else { '' }
    if ($JoinedLater) {
        $seen = if ($bid) { Get-Line $observer "^\[mp\] enemy= #$bid kind=bandit " } else { $null }
        Add-Result 'combat' "$observerLabel gets the bandit $label left with the snapshot" ([bool]$seen) "$band | $seen"
        return
    }
    if ("$arr" -match 'wolf #(\d+) arrived') {
        $wid = $Matches[1]
        $plus = Get-Line $observer "^\[mp\] enemy\+ #$wid kind=wolf "
        $hurt = Get-Line $observer "^\[mp\] enemy~ #$wid kind=wolf health="
        $gone = Get-Line $observer "^\[mp\] enemy- #$wid$"
        Add-Result 'combat' "$observerLabel sees $label's wolf, its health drop and its death" ([bool]$plus -and [bool]$hurt -and [bool]$gone) "$plus | $hurt | $gone"
    } else { Add-Result 'combat' "$observerLabel sees $label's wolf, its health drop and its death" $false 'no wolf line' }
    $bseen = if ($bid) { Get-Line $observer "^\[mp\] enemy\+ #$bid kind=bandit " } else { $null }
    Add-Result 'combat' "$observerLabel sees the bandit $label left" ([bool]$bseen) "$band | $bseen"
}

# Toolmaking (0.15, Main.MpToolmaking / MpWatchToolmaking): $name builds a Werkzeugmacher; a worker's pickaxe breaks,
# with no ready pickaxe in the stockpile it fetches wood and stone, carries them to the Werkzeugmacher and makes a stone
# pickaxe there. A live observer sees the trip stages and the new pickaxe; one joining later gets the pickaxe in the snapshot.
function Test-Toolmaking([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater) {
    $tm = Get-Line $name '^\[mp\] toolmaking:'
    Add-Result 'toolmaking' "$label builds a Werkzeugmacher; a worker's broken pickaxe is replaced by a stone pickaxe made there from stockpile material" ([bool]("$tm" -match 'ok=True')) "$tm"
    if ("$tm" -notmatch 'worker #(\d+)') {
        Add-Result 'toolmaking' "$observerLabel sees the worker's new stone pickaxe" $false 'no toolmaking line'
        return
    }
    $tuid = $Matches[1]
    if ($JoinedLater) {
        $died = Get-Line $name "^\[death\] worker #$tuid "
        if ($died) {
            $any = Get-Line $observer "^\[mp\] unit-tools= #$tuid "
            Add-Result 'toolmaking' "$observerLabel does not get the worker that fell later (defence step)" (-not $any) "$died | $any"
        } else {
            $ct = Get-Line $observer "^\[mp\] unit-tools= #$tuid .*tool1=item\.stone_pickaxe "
            Add-Result 'toolmaking' "$observerLabel gets the worker's self-made stone pickaxe with the snapshot" ([bool]$ct) "$ct"
        }
        return
    }
    $carry = Get-Line $observer "^\[mp\] unit-make~ #$tuid making=item\.stone_pickaxe stage=1 "
    $craft = Get-Line $observer "^\[mp\] unit-make~ #$tuid making=item\.stone_pickaxe stage=2 "
    $done = Get-Line $observer "^\[mp\] unit-make~ #$tuid making=- stage=0 tool1=item\.stone_pickaxe$"
    Add-Result 'toolmaking' "$observerLabel sees $label's worker carry the material, make the pickaxe and use it" ([bool]$carry -and [bool]$craft -and [bool]$done) "$carry | $craft | $done"
}

# 0.36 sync fixes (Main.MpSync36, agent C): a drawn palisade line comes back as ONE event with one place sound, and a
# bandit beyond the old fast-sync radius is reported about five times a second (smooth on the guest).
function Test-Sync36([string]$name, [string]$label) {
    $l = Get-Line $name '^\[mp\] syncfix-line: '
    $e = Get-Line $name '^\[mp\] syncfix-enemy: '
    Add-Result 'syncfix' "$label places a wall line with one command and gets one event and one sound back" ([bool]("$l" -match 'ok=True')) "$l"
    Add-Result 'syncfix' "$label sees a far bandit's position about five times a second" ([bool]("$e" -match 'ok=True')) "$e"
}

# 0.37 ways (Main.MpWays / MpWatchWays): the client draws a wall walk ("Steinmauer mit Wehrgang") with the build menu,
# the hero builds it, wooden stairs up to it and a gravel path, then walks up onto the deck; a levelling is ordered
# (LevelGroundCommand) and cancelled. The observer sees the three wall walk segments finished (one joining later gets
# them with the snapshot) and, when connected, the planned levelling.
# 0.38: stone stairs on the far side, climbed twice by a path and once straight (ways-stone); the cancelled levelling
# comes back as wood and the observer sees the plan dropped; a host walker climbs the guest's stone stairs (ways-host).
function Test-Ways([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater, [string]$HostWalker) {
    $w = Get-Line $name '^\[mp\] ways: '
    $l = Get-Line $name '^\[mp\] ways-level: '
    $st = Get-Line $name '^\[mp\] ways-stone: '
    Add-Result 'ways' "$label builds stone stairs to the wall walk and climbs them by path (twice) and straight, down again" ([bool]("$st" -match 'ok=True')) "$st"
    if ($HostWalker) {
        $hw = Get-Line $HostWalker '^\[mp\] ways-host: '
        Add-Result 'ways' "$HostWalker (host) climbs ${label}'s stone stairs onto the wall walk by path and straight" ([bool]("$hw" -match 'ok=True')) "$hw"
    }
    Add-Result 'ways' "$label draws a wall walk, the hero builds it with stairs and a path and walks up onto the deck" ([bool]("$w" -match 'ok=True')) "$w"
    Add-Result 'ways' "$label orders a levelling (planned pad) and cancels it" ([bool]("$l" -match 'ok=True')) "$l"
    $ids = @()
    if ("$w" -match 'ids=([\d,]+)') { $ids = @($Matches[1] -split ',' | Where-Object { $_ -and $_ -ne '0' }) }
    $seen = @($ids | Where-Object { (Get-Line $observer "^\[mp\] wallwalk #$_ .*done=True") -or ($JoinedLater -and (Get-Line $observer "^\[mp\] building= #$_ building\.stone_wall ")) })
    $what = if ($JoinedLater) { "gets ${label}'s finished wall walk with the snapshot" } else { "sees ${label}'s three wall walk segments finished" }
    Add-Result 'ways' "$observerLabel $what" ($ids.Count -eq 3 -and $seen.Count -eq 3) ("{0}/{1}" -f $seen.Count, $ids.Count)
    if (-not $JoinedLater -and "$l" -match 'pad=(\d+)' -and $Matches[1] -ne '0') {
        $pad = $Matches[1]
        $o = Get-Line $observer "^\[mp\] waylevel #$pad planned"
        Add-Result 'ways' "$observerLabel sees ${label}'s planned levelling" ([bool]$o) "$o"
        $od = Get-Line $observer "^\[mp\] waylevel #$pad dropped"
        Add-Result 'ways' "$observerLabel sees ${label}'s cancelled levelling disappear" ([bool]$od) "$od"
    }
}

# 0.40 one stone wall (Main.MpWall40 / MpWatchWall40): the client places a stone wall line with a stone gate in it and stairs,
# the hero builds them, walks along the top over the gate and back under it through the passage; his soldier does the
# same. The observer sees the soldier drawn up on the gate's deck (live) or the finished wall and gate (joining later).
function Test-Wall40([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater) {
    $w = Get-Line $name '^\[mp\] wall40: '
    $u = Get-Line $name '^\[mp\] wall40-unit: '
    Add-Result 'wall40' "$label builds a stone wall with a stone gate; the hero walks over the gate on top and through it below" ([bool]("$w" -match 'ok=True')) "$w"
    Add-Result 'wall40' "$label's soldier walks over the gate on top, drawn at the deck's height" ([bool]("$u" -match 'ok=True')) "$u"
    if ($JoinedLater) {
        $ids = @()
        if ("$w" -match 'ids=([\d,]+)') { $ids = @($Matches[1] -split ',' | Where-Object { $_ -and $_ -ne '0' }) }
        $seen = @($ids | Where-Object { Get-Line $observer "^\[mp\] building= #$_ building\.stone_(wall|gate) " })
        Add-Result 'wall40' "$observerLabel gets ${label}'s wall and gate with the snapshot" ($ids.Count -eq 5 -and $seen.Count -eq 5) ("{0}/{1}" -f $seen.Count, $ids.Count)
    } elseif ("$u" -match 'unit=#(\d+)') {
        $o = Get-Line $observer "^\[mp\] wall40-seen: unit #$($Matches[1]) up on gate"
        Add-Result 'wall40' "$observerLabel sees the soldier up on the gate" ([bool]("$o" -match 'ok=True')) "$o"
    } else { Add-Result 'wall40' "$observerLabel sees the soldier up on the gate" $false 'no unit line' }
}

# 0.31 walls (Main.MpWalls / MpWatchWalls): the client drags a stone wall over a palisade line (replaced in place; the
# stone defence is built as sites in the test modes) and the hero builds the drawn line to the end, then he starts a
# placed stone line by hand and goes on along it by himself. The observer sees the six stone walls finished; one
# joining later gets them with the snapshot.
function Test-Walls([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater) {
    $w = Get-Line $name '^\[mp\] walls: '
    $l = Get-Line $name '^\[mp\] walls-line: '
    Add-Result 'walls' "$label drags a stone wall over a palisade (replaced in place); the hero builds the drawn line to the end" ([bool]("$w" -match 'ok=True')) "$w"
    Add-Result 'walls' "$label's hero builds a placed stone line he started by hand and goes on along it by himself" ([bool]("$l" -match 'ok=True')) "$l"
    $ids = @()
    if ("$w" -match 'ids=([\d,]+)') { $ids += $Matches[1] -split ',' }
    if ("$l" -match 'ids=([\d,]+)') { $ids += $Matches[1] -split ',' }
    $ids = @($ids | Where-Object { $_ -and $_ -ne '0' })
    $seen = @($ids | Where-Object { (Get-Line $observer "^\[mp\] stonewall #$_ building\.stone_wall .*done=True") -or ($JoinedLater -and (Get-Line $observer "^\[mp\] building= #$_ building\.stone_wall ")) })
    $what = if ($JoinedLater) { "gets ${label}'s finished stone walls with the snapshot" } else { "sees ${label}'s six stone wall sites finished" }
    Add-Result 'walls' "$observerLabel $what" ($ids.Count -eq 6 -and $seen.Count -eq 6) ("{0}/{1}" -f $seen.Count, $ids.Count)
}

# Defence (0.14, Main.MpDefense / MpWatchDefense): $name's hero is bitten (the observer sees his health bar drop:
# PlayerHealthEvent, bar shown), builds a palisade line and a watchtower that the alarm mans and that shoots at a wolf
# (arrow events), damages one segment and destroys another (debug), and is defeated by a pack: he lies for
# GameAuthority.HeroDownSeconds (input blocked, "Du wurdest besiegt"), then stands again at the town centre. The
# observer sees the fall with the death sound, the delay and the stand-up; one joining later gets the buildings.
function Test-Defense([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater) {
    $hurt = Get-Line $name '^\[mp\] defense: hero hurt'
    $wall = Get-Line $name '^\[mp\] defense: walls='
    $down = Get-Line $name '^\[mp\] defense: hero down'
    Add-Result 'defense' "$label's hero is bitten: health drops, his own bar shows" ([bool]("$hurt" -match 'ok=True')) "$hurt"
    Add-Result 'defense' "$label builds a palisade line and a watchtower; the alarm mans it, it shoots; a segment is damaged, another destroyed" ([bool]("$wall" -match 'ok=True')) "$wall"
    Add-Result 'defense' "$label's hero is defeated: lies with the death screen (no input), stands again after the delay" ([bool]("$down" -match 'ok=True')) "$down"
    $net = if ("$hurt" -match 'net=#(\d+)') { $Matches[1] } else { '' }
    $tid = if ("$wall" -match 'tower=#(\d+)') { $Matches[1] } else { '' }
    $did = if ("$wall" -match 'damaged=#(\d+)') { $Matches[1] } else { '' }
    $xid = if ("$wall" -match 'destroyed=#(\d+)') { $Matches[1] } else { '' }
    if ($JoinedLater) {
        $tw = if ($tid) { Get-Line $observer "^\[mp\] building= #$tid building\.watchtower " } else { $null }
        $gone = if ($xid) { -not (Get-Line $observer "^\[mp\] building= #$xid ") } else { $false }
        Add-Result 'defense' "$observerLabel gets ${label}'s tower with the snapshot, not the destroyed segment" ([bool]$tw -and $gone) "$tw"
        return
    }
    $bar = if ($net) { Get-FirstLine $observer "^\[mp\] p-health #$net health=\d+ bar=0\.\d\d" } else { $null }
    Add-Result 'defense' "$observerLabel sees the health bar over ${label}'s hero drop after the bite" ([bool]$bar) "$bar"
    $arrow = if ($tid) { Get-Line $observer "^\[mp\] arrow tower=#$tid " } else { $null }
    $man = if ($tid) { Get-Line $observer "^\[mp\] bld-hp #$tid building\.watchtower hp=\d+/\d+ garrison=1" } else { $null }
    Add-Result 'defense' "$observerLabel sees the tower manned and its arrows" ([bool]$arrow -and [bool]$man) "$man | $arrow"
    $hp = if ($did) { Get-Line $observer "^\[mp\] bld-hp #$did building\.palisade hp=150/200" } else { $null }
    $rm = if ($xid) { Get-Line $observer "^\[mp\] building- #$xid$" } else { $null }
    Add-Result 'defense' "$observerLabel sees the damaged segment's hit points and the destroyed one vanish" ([bool]$hp -and [bool]$rm) "$hp | $rm"
    # the first fall and the first stand-up after it (a second fall later must not pair with an older stand-up)
    $d1 = if ($net) { Get-FirstLine $observer "^\[mp\] hero-down #$net down=True tick=" } else { $null }
    $t1x = if ("$d1" -match 'tick=(\d+)') { [long]$Matches[1] } else { -1 }
    $d2 = if ($net -and $t1x -ge 0) { Read-Log $observer | Where-Object { $_ -match "^\[mp\] hero-down #$net down=False tick=(\d+)" -and [long]$Matches[1] -gt $t1x } | Select-Object -First 1 } else { $null }
    $snd = if ($net) { Get-Line $observer "^\[death\] player $net down at .* sound player_death" } else { $null }
    # 0.37: the lying time in the server's simulation ticks (the events' tick=), 4 s = 120 ticks at 30 a second, ±1
    $t1 = if ("$d1" -match 'tick=(\d+)') { [long]$Matches[1] } else { -1 }
    $lay = if ($t1 -ge 0 -and "$d2" -match 'tick=(\d+)') { [long]$Matches[1] - $t1 } else { -1 }
    Add-Result 'defense' "$observerLabel sees ${label}'s hero fall (death sound), lie 4 s (120 ticks) and stand again" ([bool]$snd -and $lay -ge 119 -and $lay -le 121) ("$snd | lay $lay ticks")
}

# inside (hidden); mining is sped up and they carry stone to the store. The observer sees them inside (count) and the stone arrive;
# an observer joining later (-JoinedLater) sees the mine and its count.
function Test-Mine([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater) {
    $m = Get-Line $name '^\[mp\] mine: '
    Add-Result 'mine' "$label builds a mine; workers go inside (hidden) and bring stone out to the store" ([bool]("$m" -match 'ok=True')) "$m"
    if (-not $observer) { return }
    if ("$m" -match 'mine #(\d+) .*stone=(\d+)->(\d+)') {
        $mid = $Matches[1]; $s1 = $Matches[3]
        if ($JoinedLater) {
            $seen = Get-FirstLine $observer "^\[mp\] mine[=~] #$mid inside=\d"
            Add-Result 'mine' "$observerLabel sees ${label}'s mine and its worker count" ([bool]$seen) "$seen"
        } else {
            $in = Get-FirstLine $observer "^\[mp\] mine[=~] #$mid inside=[1-9]"
            $out = Get-Line $observer "^\[mp\] mine[=~] #$mid inside=0"
            Add-Result 'mine' "$observerLabel sees ${label}'s workers vanish into the mine and come out again" ([bool]$in -and [bool]$out) "$in | $out"
            $st = Get-FirstLine $observer "^\[mp\] village~ .*item\.stone=$s1( |$)"
            Add-Result 'mine' "$observerLabel sees the mined stone arrive in the stockpile (stone=$s1)" ([bool]$st) "$st"
        }
    } else { Add-Result 'mine' "$observerLabel sees ${label}'s mine" $false "no mine: $m" }
}

# Iron (0.34, Main.MpIron / LogSeenIron in TourIron.cs): a mine on an iron vein brings its share of the loads as iron ore
# (the build menu shows the share); the upgrade to level 3 needs iron bars; the furnace smelts 2 ore into 1 bar. The
# observer (the host, which runs the authority) logs its own share and loads of that mine and the bars in the furnace.
function Test-Iron([string]$name, [string]$label, [string]$observer, [string]$observerLabel) {
    $m = Get-Line $name '^\[mp\] iron: '
    Add-Result 'iron' "$label builds a mine on an iron vein; its share of the loads is iron ore (the build menu shows the share)" ([bool]("$m" -match 'ok=True')) "$m"
    $c = Get-Line $name '^\[mp\] iron-coal: '
    Add-Result 'iron' "$label builds a mine on a coal vein; its share of the loads is coal, never iron ore (the build menu shows 'Kohle: N %')" ([bool]("$c" -match 'ok=True')) "$c"
    $u = Get-Line $name '^\[mp\] iron-upgrade: '
    Add-Result 'iron' "${label}: the upgrade to level 3 is refused without iron bars and starts with them (cancel refunds)" ([bool]("$u" -match 'ok=True')) "$u"
    $f = Get-Line $name '^\[mp\] iron-furnace: '
    Add-Result 'iron' "${label}: the furnace smelts 4 iron ore with mined coal into 2 iron bars, she takes them out" ([bool]("$f" -match 'ok=True')) "$f"
    if (-not $observer) { return }
    if ("$m" -match 'mine #(\d+) share=(\d+) ') {
        $mid = $Matches[1]; $sh = [int]$Matches[2]
        $seen = Get-Line $observer "^\[mp\] seen-iron id=$mid kind=iron share=$sh loads=\d+ ore=\d+ authority=1"
        $okL = $false
        if ("$seen" -match 'loads=(\d+) ore=(\d+)') {
            $n = [int]$Matches[1]; $o = [int]$Matches[2]
            # 0.43: within 2 like the client's own check (TourIron.cs): with the mine's stone full its miners keep only the ore (GameAuthority.Mine.cs MineNext)
            $okL = $n -ge 8 -and [math]::Abs($o - [math]::Floor($n * $sh / 100.0)) -le 2
        }
        Add-Result 'iron' "$observerLabel's authority has the same iron share ($sh %) for ${label}'s mine and mined that share of its loads as ore" $okL "$seen"
    } else { Add-Result 'iron' "$observerLabel sees ${label}'s iron mine" $false "no mine: $m" }
    if ("$c" -match 'mine #(\d+) share=(\d+) ') {
        $cid = $Matches[1]; $csh = [int]$Matches[2]
        $cseen = Get-Line $observer "^\[mp\] seen-iron id=$cid kind=coal share=$csh loads=\d+ ore=\d+ authority=1"
        $okC = $false
        if ("$cseen" -match 'loads=(\d+) ore=(\d+)') {
            $n = [int]$Matches[1]; $o = [int]$Matches[2]
            $okC = $n -ge 8 -and [math]::Abs($o - [math]::Floor($n * $csh / 100.0)) -le 2
        }
        Add-Result 'iron' "$observerLabel's authority has the same coal share ($csh %) for ${label}'s coal mine and mined that share of its loads as coal" $okC "$cseen"
    } else { Add-Result 'iron' "$observerLabel sees ${label}'s coal mine" $false "no mine: $c" }
    if ("$f" -match 'iron-furnace: #(\d+) bars=') {
        $fid = $Matches[1]
        $fs = Get-FirstLine $observer "^\[mp\] seen-iron-furnace id=$fid bars=[12]"
        Add-Result 'iron' "$observerLabel sees the iron bars in ${label}'s furnace" ([bool]$fs) "$fs"
    } else { Add-Result 'iron' "$observerLabel sees the iron bars in ${label}'s furnace" $false "no furnace: $f" }
}

# Terrain levels (0.35, Main.MpTerrain35 / MpWatchTerrain35): every client logs the ground around the world spawn
# (generator 3 plus synced edits) - all must match; Anna walks to a cliff (never climbing steeper than 40 degrees), the
# build menu snaps a mine into it; the late joiner sees the mine with the same turn, set into the rock by its own view.
function Test-Terrain35([string]$name, [string]$label, [string[]]$peers, [string]$observer, [string]$observerLabel) {
    $t = Get-Line $name '^\[mp\] terrain35: '
    Add-Result 'terrain35' "$label snaps a mine into a cliff; the hero never climbs a face steeper than 40 degrees" ([bool]("$t" -match 'ok=True')) "$t"
    $first = Get-FirstLine $name '^\[mp\] terrain35 ground: '
    $last = Get-Line $name '^\[mp\] terrain35 ground: '
    foreach ($peer in $peers) {
        # Points under player edits are left out; a peer is compared with Anna's line from the same edit state
        # (her join line, or the one when she left - a later joiner already has her ramps).
        $g = Get-FirstLine $peer '^\[mp\] terrain35 ground: '
        $g0 = if ("$g" -eq "$first") { $first } else { $last }
        Add-Result 'terrain35' "$peer has the same ground near the spawn as $label (cliffs included)" ([bool]$g0 -and "$g" -eq "$g0" -and "$g0" -notmatch 'steep=0 ') "$g0 | $g"
    }
    if (-not $observer) { return }
    if ("$t" -match 'mine #(\d+) at (-?\d+),(-?\d+) turn (\d)') {
        $seen = Get-FirstLine $observer "^\[mp\] terrain35[=~] #$($Matches[1]) at $($Matches[2]),$($Matches[3]) turn $($Matches[4]) cliffset=True"
        Add-Result 'terrain35' "$observerLabel sees ${label}'s mine set into the cliff (same turn)" ([bool]$seen) "$seen"
    } else { Add-Result 'terrain35' "$observerLabel sees ${label}'s mine in the cliff" $false "no mine: $t" }
}

# Building windows (0.15, Main.MpBuildingUi / MpWatchMill): a click on a mill opens its window and does not start the
# hero's work, "Mitarbeiten" there does and "Mitarbeit beenden" ends it (observers: "[mp] herowork ..."); a miller grinds
# inside the mill, 8 grain per bread (observers: "[mp] mill~ #id inside=1", "[mp] mill-batch #id"); saplings go from
# the inventory into a forester and one comes back (observers: the forester's storage in "[mp] building~/=" lines).
function Test-BuildingUi([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater) {
    $w = Get-Line $name '^\[mp\] buildingui-window: '
    Add-Result 'buildingui' "$label clicks a mill: its window opens, the hero does not work; no Mitarbeiten there (0.34), the command is refused" ([bool]("$w" -match 'ok=True')) "$w"
    $m = Get-Line $name '^\[mp\] buildingui-mill: '
    Add-Result 'buildingui' "$label's miller grinds inside the mill (hidden), 6 grain per bread, and comes out" ([bool]("$m" -match 'ok=True')) "$m"
    $f = Get-Line $name '^\[mp\] buildingui-forester: '
    Add-Result 'buildingui' "$label puts saplings into a forester and takes one back out" ([bool]("$f" -match 'ok=True')) "$f"
    $batch = Get-Line $name '^\[mp\] mill-batch #'
    Add-Result 'buildingui' "${label}: one mill update shows 6 grain taken and 1 bread made" ([bool]$batch) "$batch"
    if (-not $observer) { return }
    if ("$w" -match 'mill #(\d+) net=(\d+) ') {
        $mid = $Matches[1]; $nid = $Matches[2]
        if ($JoinedLater) {
            $seen = Get-FirstLine $observer "^\[mp\] mill= #$mid "
            Add-Result 'buildingui' "$observerLabel sees ${label}'s mill (snapshot)" ([bool]$seen) "$seen"
        } else {
            # 0.34: the hero works only on the field: no "Mitarbeiten" at the mill, the observer never sees him work there.
            $on = Get-Line $observer "^\[mp\] herowork net=$nid building=#$mid working=True"
            Add-Result 'buildingui' "$observerLabel never sees ${label}'s hero work at the mill (0.34: no Mitarbeiten there)" (-not $on) "$on"
            $in = Get-FirstLine $observer "^\[mp\] mill[=~] #$mid inside=1 "
            Add-Result 'buildingui' "$observerLabel sees ${label}'s miller vanish into the mill" ([bool]$in) "$in"
            $ob = Get-FirstLine $observer "^\[mp\] mill-batch #$mid "
            Add-Result 'buildingui' "$observerLabel sees a batch of ${label}'s mill (6 grain -> 1 bread)" ([bool]$ob) "$ob"
        }
    } else { Add-Result 'buildingui' "$observerLabel sees ${label}'s mill" $false "no window line: $w" }
    if ("$f" -match 'forester #(\d+) ') {
        $fid = $Matches[1]
        $st = Get-Line $observer "^\[mp\] building[~=] #$fid (.* )?storage=.*sapling_(broadleaf|conifer)"
        if (-not $st -and $JoinedLater) {
            # 0.42: the forester may have planted them before the late join: then the snapshot shows them in the ground.
            $planted = Get-Line $name '^\[mp\] forest~ \S+ sapling at .* broadleaf'
            $ground = Get-Line $observer '^\[mp\] forest= \S+ sapling at .* broadleaf'
            if ($planted -and $ground) { $st = "planted before the join: $ground" }
        }
        Add-Result 'buildingui' "$observerLabel sees the saplings in ${label}'s forester" ([bool]$st) "$st"
    } else { Add-Result 'buildingui' "$observerLabel sees the saplings in ${label}'s forester" $false "no forester line: $f" }
}

# Town centre (0.13, Main.MpTownCentre): the client takes stone out of the stockpile, drinks at the town centre (the
# server raises the water over several seconds and takes it from the village water stock) and a well with a worker
# fills the water stock; the observer sees the stockpile after the withdrawal and the water stock drop.
function Test-TownCentre([string]$name, [string]$label, [string[]]$observers, [string]$observerLabel) {
    $t = Get-Line $name '^\[mp\] towncentre withdraw: '
    Add-Result 'towncentre' "$label takes stone out of the stockpile at the town centre" ([bool]("$t" -match 'ok=True')) "$t"
    $d = Get-Line $name '^\[mp\] towncentre drink: '
    Add-Result 'towncentre' "$label drinks at the town centre: the server raises the water over several seconds, paid from the water stock" ([bool]("$d" -match 'ok=True')) "$d"
    $wl = Get-Line $name '^\[mp\] towncentre well: '
    Add-Result 'towncentre' "$label builds a well whose worker fills the water stock" ([bool]("$wl" -match 'ok=True')) "$wl"
    $wd = Get-Line $name '^\[mp\] towncentre welldrink: ' # 0.31
    Add-Result 'towncentre' "$label drinks at the well (free, through the authority); the town centre then refers to the well" ([bool]("$wd" -match 'ok=True')) "$wd"
    if (-not $observers) { return }
    if ("$t" -match '-> item\.stone=(\d+)') {
        $after = $Matches[1]
        $seen = $observers | ForEach-Object { Get-Line $_ "^\[mp\] village[=~] .*item\.stone=$after " } | Where-Object { $_ } | Select-Object -First 1
        Add-Result 'towncentre' "$observerLabel sees ${label}'s withdrawal in the stockpile" ([bool]$seen) "$seen"
    } else { Add-Result 'towncentre' "$observerLabel sees ${label}'s withdrawal in the stockpile" $false "no withdraw line: $t" }
    if ("$d" -match '-> village\.water=(\d+)') {
        $after = $Matches[1]
        $seen = $observers | ForEach-Object { Get-Line $_ "^\[mp\] village[=~] .*village\.water=$after " } | Where-Object { $_ } | Select-Object -First 1
        Add-Result 'towncentre' "$observerLabel sees the water stock drop after ${label}'s drinking" ([bool]$seen) "$seen"
    } else { Add-Result 'towncentre' "$observerLabel sees the water stock drop after ${label}'s drinking" $false "no drink line: $d" }
}

# Food as items and worker food (0.15, Main.MpFoodStock / MpWatchFoodStock): the client takes bread out of the stockpile,
# gives bread to a new worker (it eats one when hungry), takes the rest back, then the hungry worker fetches food from the
# stockpile by itself; the observer sees the bread in the stockpile and the worker's food slot.
function Test-FoodStock([string]$name, [string]$label, [string[]]$observers, [string]$observerLabel) {
    $t = Get-Line $name '^\[mp\] foodstock withdraw: '
    Add-Result 'foodstock' "$label takes bread (a real food item) out of the stockpile" ([bool]("$t" -match 'ok=True')) "$t"
    $wk = Get-Line $name '^\[mp\] foodstock worker: '
    Add-Result 'foodstock' "$label gives bread to a worker, it eats one when hungry, $label takes the rest back" ([bool]("$wk" -match 'ok=True')) "$wk"
    $fe = Get-Line $name '^\[mp\] foodstock fetch: '
    Add-Result 'foodstock' "${label}'s hungry worker fetches food from the stockpile and eats" ([bool]("$fe" -match 'ok=True')) "$fe"
    if (-not $observers) { return }
    if ("$t" -match '-> item\.bread=(\d+)') {
        $after = $Matches[1]
        $seen = $observers | ForEach-Object { Get-Line $_ "^\[mp\] village[=~] .*item\.bread=$after " } | Where-Object { $_ } | Select-Object -First 1
        Add-Result 'foodstock' "$observerLabel sees ${label}'s bread withdrawal in the stockpile" ([bool]$seen) "$seen"
    } else { Add-Result 'foodstock' "$observerLabel sees ${label}'s bread withdrawal in the stockpile" $false "no withdraw line: $t" }
    if ("$wk" -match 'worker: #(\d+) ') {
        $uid = $Matches[1]
        $g = $observers | ForEach-Object { Get-FirstLine $_ "^\[mp\] unit-food~ #$uid food=item\.bread:2 " } | Where-Object { $_ } | Select-Object -First 1
        # After the take-back the slot is empty and the worker hungry (band 2); a later line shows the fetched food eaten (band 0).
        $f = $null
        foreach ($o in $observers) {
            $lines = @(Read-Log $o | Where-Object { $_ -match "^\[mp\] unit-food~ #$uid " })
            $hungry = -1
            for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i] -match 'food=-:0 band=2 ') { $hungry = $i } }
            if ($hungry -ge 0) { $f = $lines[($hungry + 1)..($lines.Count)] | Where-Object { $_ -match 'food=item\.[a-z_]+:\d+ band=0 ' } | Select-Object -First 1 }
            if ($f) { break }
        }
        Add-Result 'foodstock' "$observerLabel sees the bread in the worker's food slot and the food it fetched later" ([bool]$g -and [bool]$f) "$g | $f"
    } else { Add-Result 'foodstock' "$observerLabel sees the worker's food slot" $false "no worker line: $wk" }
}

# Forestry (0.13, Main.MpForestry / MpWatchForestry): the client's forester plants saplings carried from the stockpile in
# its moved work area, the client plants one as the hero, a stump vanishes, all grow; the observer sees all of it.
function Test-Forestry([string]$name, [string]$label, [string]$observer, [string]$observerLabel) {
    $f = Get-Line $name '^\[mp\] forestry: '
    Add-Result 'forestry' "${label}: forester plants saplings from the store in its moved area, the hero plants one, a stump vanishes" ([bool]("$f" -match 'ok=True')) "$f"
    if (-not $observer) { return }
    if ("$f" -match 'forester #(\d+) .*planted=(\S+) hero=(\S+) stump=(\S+):') {
        $fid = $Matches[1]; $ids = @($Matches[2] -split ';') + @($Matches[3]); $stump = $Matches[4]
        $seen = @($ids | Where-Object { $_ } | ForEach-Object { Get-Line $observer "^\[mp\] forest[=~] $([regex]::Escape($_)) (sapling|tree|stump|cleared)" }) # 0.20: a worker may fell a grown tree before the late joiner arrives; a stump is the true state
        $allSeen = ($seen.Count -eq @($ids | Where-Object { $_ }).Count) -and -not ($seen | Where-Object { -not $_ })
        Add-Result 'forestry' "$observerLabel sees ${label}'s planted saplings and trees (forester and hero)" $allSeen "$($seen -join ' | ')"
        $grown = @($ids | Where-Object { $_ } | ForEach-Object { Get-Line $observer "^\[mp\] forest[=~] $([regex]::Escape($_)) tree " })
        Add-Result 'forestry' "$observerLabel sees them grown into trees" (-not ($grown | Where-Object { -not $_ }) -and $grown.Count -gt 0) "$($grown -join ' | ')"
        # 0.15: in the full run a forester may replant the cleared spot before a late joiner arrives (sapling = stump gone too).
        $cl = Get-Line $observer "^\[mp\] forest[=~] $([regex]::Escape($stump)) (cleared|sapling )"
        Add-Result 'forestry' "$observerLabel sees the stump vanish" ([bool]$cl) "$cl"
        # 0.34 regrowth: a sapling dropped on the cleared spot takes root (wild); then the hero pulls it out again (cleared).
        if ("$f" -match ' wild=(\S+):') {
            $wildId = $Matches[1]
            $wl = Get-FirstLine $observer "^\[mp\] forest[=~] $([regex]::Escape($wildId)) sapling .* wild"
            # A late joiner may arrive after the pull: its first look (snapshot "forest=") already shows the cleared spot.
            $first = Get-FirstLine $observer "^\[mp\] forest[=~] $([regex]::Escape($wildId)) "
            $late = (-not $wl) -and ("$first" -match '^\[mp\] forest= .* cleared')
            Add-Result 'forestry' "$observerLabel sees a dropped sapling take root on the cleared stump spot (0.34)" ([bool]$wl -or $late) $(if ($wl) { "$wl" } else { "joined after the pull: $first" })
            $last = Get-Line $observer "^\[mp\] forest[=~] $([regex]::Escape($wildId)) "
            Add-Result 'forestry' "$observerLabel sees ${label}'s hero pull it out (0.34: the spot is cleared again)" (([bool]$wl -or $late) -and "$last" -match ' cleared') "$last"
        } else { Add-Result 'forestry' "$observerLabel sees a dropped sapling take root on the cleared stump spot (0.34)" $false "no wild id: $f" }
        $area = Get-Line $observer "^\[mp\] forest-area #$fid "
        Add-Result 'forestry' "$observerLabel sees the moved work area" ([bool]$area) "$area"
    } else { Add-Result 'forestry' "$observerLabel sees ${label}'s planted saplings and trees (forester and hero)" $false "no forestry line: $f" }
}

# Field care (0.13, Main.MpFieldCare / MpWatchFieldCare): the client builds a field, its farmer tends it while the grain grows
# (job text on the mirrored unit, the growth timer jumps ahead), the harvest is the usual amount; the observer sees the
# care actions and the growth jumping ahead.
function Test-FieldCare([string]$name, [string]$label, [string]$observer, [string]$observerLabel) {
    $c = Get-Line $name '^\[mp\] fieldcare: '
    Add-Result 'fieldcare' "$label sees her farmer tend the growing field (job text, growth ahead) and the usual harvest" ([bool]("$c" -match 'ok=True')) "$c"
    if (-not $observer) { return }
    if ("$c" -match 'field #(\d+) ') {
        $fid = $Matches[1]
        $task = Get-FirstLine $observer "^\[mp\] fieldcare-task #\d+ field=#$fid text=(Feld gie|Unkraut j|Boden lockern)"
        $boost = Get-FirstLine $observer "^\[mp\] fieldcare-boost #$fid \+\d\.\d s"
        Add-Result 'fieldcare' "$observerLabel sees ${label}'s farmer tend the field and its growth jump ahead" ([bool]$task -and [bool]$boost) "$task | $boost"
    } else { Add-Result 'fieldcare' "$observerLabel sees ${label}'s farmer tend the field and its growth jump ahead" $false "no field: $c" }
}

# Animal husbandry (0.14, Main.MpAnimals / MpWatchHerds): the client builds a chicken coop, its herder slaughters the hen
# above the capacity (meat) and collects eggs, the client switches "Ueberschuss schlachten" off and buys a hen for Nahrung;
# the observer sees the herd count change and the products arrive in the coop (a later joiner: the final herd).
function Test-Animals([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater) {
    $a = Get-Line $name '^\[mp\] animals: '
    Add-Result 'animals' "$label builds a chicken coop; the herder slaughters the surplus and collects eggs; switch and buying work" ([bool]("$a" -match 'ok=True')) "$a"
    if (-not $observer) { return }
    if ("$a" -match 'coop #(\d+) ') {
        $cid = $Matches[1]
        $final = Get-Line $observer "^\[mp\] herd[=~] #$cid building\.coop count=4 slaughter=False "
        if ($JoinedLater) {
            # The herd keeps growing on the server after she left (switch off: up to the capacity of 6).
            $final = Get-Line $observer "^\[mp\] herd[=~] #$cid building\.coop count=[4-6] slaughter=False "
            Add-Result 'animals' "$observerLabel sees ${label}'s coop with its herd (4-6 hens, switch off)" ([bool]$final) "$final"
        } else {
            $surplus = Get-FirstLine $observer "^\[mp\] herd~ #$cid building\.coop count=7 "
            $meat = Get-FirstLine $observer "^\[mp\] herd~ #$cid building\.coop count=6 .*meat=[1-9]"
            $eggs = Get-FirstLine $observer "^\[mp\] herd~ #$cid building\.coop .*egg=[1-9]"
            Add-Result 'animals' "$observerLabel sees the hen count of ${label}'s coop change (surplus, slaughter, bought)" ([bool]$surplus -and [bool]$meat -and [bool]$final) "$surplus | $meat | $final"
            Add-Result 'animals' "$observerLabel sees eggs and meat arrive in ${label}'s coop" ([bool]$eggs -and [bool]$meat) "$eggs"
        }
    } else { Add-Result 'animals' "$observerLabel sees ${label}'s coop" $false "no coop: $a" }
}

# Ramp (0.14, Main.MpRamp / MpWatchRamp / MpRampHost): the client draws a ramp with the build menu's ramp tool, the hero
# builds its site, the ground follows the ramp and the hero walks up. The observer (connected or joining later) logs the
# ramp with its own ground height at the point where the ramp changes the ground most (match=True: same as the ramp);
# a host observer also walks up the guest's ramp; the server saves it (entities/terrain.json).
function Test-Ramp([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater, [string]$HostWalker, $World) {
    $r = Get-Line $name '^\[mp\] ramp: '
    Add-Result 'ramp' "$label draws a ramp, the hero builds it, the ground follows and the hero walks up" ([bool]("$r" -match 'ok=True')) "$r"
    if (-not ("$r" -match ' #(\d+) ')) {
        if ($observer) { Add-Result 'ramp' "$observerLabel sees ${label}'s ramp" $false "no ramp: $r" }
        return
    }
    $rid = $Matches[1]
    if ($observer) {
        if ($JoinedLater) {
            $seen = Get-FirstLine $observer "^\[mp\] ramp= #$rid done=True .*match=True"
            Add-Result 'ramp' "$observerLabel gets ${label}'s finished ramp with the snapshot (own ground follows it)" ([bool]$seen) "$seen"
        } else {
            $plan = Get-FirstLine $observer "^\[mp\] ramp[=~] #$rid done=False"
            $seen = Get-Line $observer "^\[mp\] ramp~ #$rid done=True .*match=True"
            Add-Result 'ramp' "$observerLabel sees ${label}'s planned ramp and then the ground follow the finished one" ([bool]$plan -and [bool]$seen) "$plan | $seen"
        }
    }
    if ($HostWalker) {
        $hw = Get-Line $HostWalker '^\[mp\] ramp-host: '
        Add-Result 'ramp' "$observerLabel walks up ${label}'s ramp" ([bool]("$hw" -match 'ok=True')) "$hw"
    }
    if ($World) {
        $file = Join-Path $World.FullName 'entities/terrain.json'
        Add-Result 'ramp' 'server saves the ramp (entities/terrain.json)' ([bool]((Test-Path $file) -and ((Get-Content $file -Raw) -match '"done": true'))) "$file"
    }
}

# Building upgrades (0.15, Main.MpUpgrades / MpWatchUpgrades): the client places a sawmill, starts its upgrade (the stockpile
# pays wood and stone), a debug command finishes it; the observer sees the running upgrade and level 2 with 6 storage slots
# (a later joiner: level 2 with the snapshot).
function Test-Upgrades([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater) {
    $u = Get-Line $name '^\[mp\] upgrades: '
    Add-Result 'upgrades' "$label places a sawmill and upgrades it to level 2 (paid from the stockpile)" ([bool]("$u" -match 'ok=True')) "$u"
    if (-not $observer) { return }
    if ("$u" -match 'sawmill #(\d+) ') {
        $sid = $Matches[1]
        $final = Get-Line $observer "^\[mp\] upgrade[=~] #$sid building\.sawmill level=2 running=False slots=6"
        if ($JoinedLater) {
            Add-Result 'upgrades' "$observerLabel gets ${label}'s level 2 sawmill with the snapshot" ([bool]$final) "$final"
        } else {
            $run = Get-FirstLine $observer "^\[mp\] upgrade~ #$sid building\.sawmill level=1 running=True"
            Add-Result 'upgrades' "$observerLabel sees ${label}'s sawmill being upgraded and then at level 2" ([bool]$run -and [bool]$final) "$run | $final"
        }
    } else { Add-Result 'upgrades' "$observerLabel sees ${label}'s upgraded sawmill" $false "no sawmill: $u" }
}

# Building windows (0.31, Main.MpBuildingWindows / MpWatchBuildingWindows): the client places a watchtower, sets its
# crew limit to 0 and back (SetCrewCommand: the observer sees crew=0, then crew=all) and spawns two soldiers (debug),
# which every mirror counts apart from the workers (VillageEvent.Soldiers), then clears them again.
function Test-BuildingWindows([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater) {
    $u = Get-Line $name '^\[mp\] buildingwindows: '
    Add-Result 'buildingwindows' "$label sets a watchtower's crew limit and sees soldiers apart from workers" ([bool]("$u" -match 'ok=True')) "$u"
    $sw = Get-Line $name '^\[mp\] towerswap: ' # 0.33: "Hinauswerfen" swaps the archer, the limit stays
    Add-Result 'buildingwindows' "$label swaps a watchtower archer (an idle archer takes the place, the limit stays)" ([bool]("$sw" -match 'ok=True')) "$sw"
    if (-not $observer -or $JoinedLater) { return }
    if ("$u" -match 'tower #(\d+) ') {
        $tid = $Matches[1]
        $zero = Get-FirstLine $observer "^\[mp\] crew~ #$tid building\.watchtower crew=0"
        $all = Get-Line $observer "^\[mp\] crew~ #$tid building\.watchtower crew=all"
        Add-Result 'buildingwindows' "$observerLabel sees ${label}'s watchtower crew limit 0 and back to every place" ([bool]$zero -and [bool]$all) "$zero | $all"
        $sold = Get-FirstLine $observer '^\[mp\] soldiers~ team=1 n=[2-9]'
        Add-Result 'buildingwindows' "$observerLabel counts ${label}'s soldiers apart from the workers" ([bool]$sold) "$sold"
    } else { Add-Result 'buildingwindows' "$observerLabel sees ${label}'s watchtower crew" $false "no tower: $u" }
}

# Soldiers' blows (0.33, Main.MpTroopStrike): a Krieger of the client fights a wolf; every blow starts with a UnitStrikeEvent
# and its damage arrives one wind-up later, while the soldier's swing on the client is at its hit.
function Test-TroopStrike([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] troopstrike: '
    Add-Result 'troopstrike' "$label's Krieger hits a wolf one wind-up after each blow starts, the swing is at its hit then (0.33)" ([bool]("$s" -match 'ok=True')) "$s"
}

# Arrows (0.36, Main.MpCombat36): the client's hero shoots a wolf with the bow; the damage comes one flight after the arrow.
function Test-Combat36([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] combat36: '
    Add-Result 'projectiles' "$label's arrow hurts the wolf only when it arrives (0.36)" ([bool]("$s" -match 'ok=True')) "$s"
}

# Buildings and workers (0.34, Main.MpBuildings34): the client's chest is torn down over time (RemoveBuildingCommand with
# Timed): Building.Demolish arrives, the hero hammers it, the chest goes at 100 % and the planks come back.
function Test-Buildings34([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] buildings34: '
    Add-Result 'buildings34' "$label tears her chest down over time: bar running, the hero hammers, removed and refunded only at 100 % (0.34)" ([bool]("$s" -match 'ok=True')) "$s"
}

# Buildings (0.36, Main.MpBuildings36): the client's chest is damaged below 20 % (DebugDamageBuildingCommand): a storage
# move is refused by the server, a click makes the hero repair it until it works again; a diagonal Flechtzaun line and a
# 45° gate placed over it through the build menu (rotation 4 comes back from the server, the fence under it replaced).
function Test-Buildings36([string]$name, [string]$label) {
    foreach ($pair in @(@('chest #', "$label's chest below 20 %: storage refused, a click repairs it, it works again (0.36)"),
                        @('Flechtzaun line', "$label draws a diagonal Flechtzaun and puts a 45° gate into it (0.36)"))) {
        $s = Get-Line $name ('^\[mp\] buildings36: ' + [regex]::Escape($pair[0]))
        Add-Result 'buildings36' $pair[1] ([bool]("$s" -match 'ok=True')) "$s"
    }
}

# Kriegsakademie (0.37, Main.MpWarAcademy): the client places a Kriegsakademie through the build menu, a military tech
# sent to a Kaserne is refused by the server (German notice, server log), in the academy it is queued and researched.
function Test-WarAcademy([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] academy: '
    Add-Result 'academy' "$label places a Kriegsakademie; Befiederte Pfeile is refused in the Kaserne and researched in the academy (0.37)" ([bool]("$s" -match 'ok=True')) "$s"
    $r = Get-Line 'server' '^\[tech\] #\d+ refused research tech\.fletching: .*Kriegsakademie'
    Add-Result 'academy' 'the server logs the military research refused in the Kaserne (0.37)' ([bool]$r) "$r"
}

# Windows and selection (0.36, Main.MpWindows36): the client gives bread and stone to its own worker (WorkerGiveCommand:
# only what fits arrives in the food slot, the stone stays) and takes a worker out of a building (KickOutCommand).
function Test-Windows36([string]$name, [string]$label) {
    $g = Get-Line $name '^\[mp\] windows36: give: '
    Add-Result 'windows36' "$label gives bread to her worker: only what fits arrives in his food slot, stone is refused (0.36)" ([bool]("$g" -match 'ok=True')) "$g"
    $k = Get-Line $name '^\[mp\] windows36: Rausholen: '
    Add-Result 'windows36' "$label takes her worker out of a building: inside on the client, out and idle after Rausholen (0.36)" ([bool]("$k" -match 'ok=True')) "$k"
}

# 0.40 (Main.MpUi40): with "Gedankenlenkung" a click in the free camera opens the far town centre look-only, the server
# refuses taking out and putting in from afar; "Rausholen" empties the open window's list at once and the worker stays out.
function Test-Ui40([string]$name, [string]$label) {
    $f = Get-Line $name '^\[mp\] ui40: far town centre'
    Add-Result 'ui40' "$label opens the far town centre in the free camera: look-only, work distribution works, the server refuses goods from afar (0.40)" ([bool]("$f" -match 'ok=True')) "$f"
    $r = Get-Line $name '^\[mp\] ui40: Rausholen: '
    Add-Result 'ui40' "$label takes a worker out: gone from the open list at once, stays out while the work distribution changes (0.40)" ([bool]("$r" -match 'ok=True')) "$r"
}

# Portals 0.42 (Main.MpPortals42): her name for a portal comes back from the server (window, map, the preview of a third
# portal lists it with its distance); "Ausbauen" raises the level, 650 m range, the far portal is reachable and she goes.
function Test-Portals42([string]$name, [string]$label) {
    foreach ($pair in @(@('name', "$label names her portal; the server's name shows in the window, on the map and in the placement preview with its distance (0.42)"),
                        @('upgrade', "$label upgrades her portal to level 2: 650 m, the far portal is in range and she travels there (0.42)"))) {
        $s = Get-Line $name ('^\[mp\] portals42: ' + [regex]::Escape($pair[0]))
        Add-Result 'portals42' $pair[1] ([bool]("$s" -match 'ok=True')) "$s"
    }
}

# 0.42 (agent C, Main.MpUi42C): the Sägewerk's wood reserve comes back from the server, a stone dropped on the chest window
# goes in through the server, a right click on the own store opens its window and stores nothing.
function Test-Ui42C([string]$name, [string]$label) {
    foreach ($pair in @(@('sawmill', "$label sets the sawmill's wood reserve, the server sends it back (0.42)"),
                        @('drop:', "$label drops a stone on her chest window: it goes in through the server (0.42)"),
                        @('right click:', "$label right-clicks her store: its window opens, nothing goes in by itself (0.42)"))) {
        $s = Get-Line $name ('^\[mp\] ui42c: ' + [regex]::Escape($pair[0]))
        Add-Result 'ui42c' $pair[1] ([bool]("$s" -match 'ok=True')) "$s"
    }
}

# Worker AI (0.36, Main.MpWorkerAi36): the client places a Holzfällerhütte and moves its work area; a worker of hers is
# bitten by a wolf and she sees it fleeing with the wait reason "Flieht vor Gefahr" (Unit.WaitReason with the unit).
# Portals (0.37, Main.MpPortals): the client's portal (placed, finished by a test command) and a second one ~120 m away:
# "Reisen" in the portal window moves her there through the server and the store pays the fee; she binds the first as
# Heimportal, two workers sent onto the second step through to it, "Zum Heimportal" brings her back.
# 0.38 (Main.MpPortals38): the workers' trip is synced and survives a save+load of the server's units; a wolf and a
# hostile faction's raider attack the second portal (a neutral one's not); destroying it stops workers on their way.
function Test-Portals([string]$name, [string]$label) {
    foreach ($pair in @(@('trip window', "$label travels through her portal to the second one; the store pays the fee (0.37)"),
                        @('Heimportal bound', "$label binds a Heimportal and sends two workers through to it (0.37)"),
                        @('back through', "$label comes back through the Heimportal (0.37)"),
                        @('walked into', "$label walks into the bound portal: warm-up, then in front of the other gate; back the same way (0.40)"),
                        @('walked away', "$label leaves the gate during the warm-up: no trip, no fee (0.40)"),
                        @('trip seen by the client', "$label sees her workers' portal trip; it survives a save and load on the server (0.38)"),
                        @('a wolf attacks the portal', "$label sees a wolf attack a portal (0.38)"),
                        @('raider', "$label sees a hostile faction's raider attack a portal, a neutral one's not (0.38)"),
                        @('destination destroyed', "$label's workers stop when the Heimportal is destroyed on their way (0.38)"))) {
        $s = Get-Line $name ('^\[mp\] portals: ' + [regex]::Escape($pair[0]))
        Add-Result 'portals' $pair[1] ([bool]("$s" -match 'ok=True')) "$s"
    }
}

function Test-WorkerAi36([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] workerai36: '
    Add-Result 'workerai36' "$label's woodcutter hut area moves; her bitten worker flees and she sees why (0.36)" ([bool]("$s" -match 'ok=True')) "$s"
}

# Woodcutter hut and weapon smith (0.38, Main.MpHut38 / MpSmith38): the client clicks her Holzfällerhütte (pick, hover,
# window), sets radius 8 by the slider and moves the centre away; her smith works hidden inside, a carrier brings
# the wood and takes the weapons.
function Test-Hut38([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] hut38: '
    Add-Result 'hut38' "$label clicks her Holzfaellerhuette: window opens, radius 8 and the moved centre come back from the server (0.38)" ([bool]("$s" -match 'ok=True')) "$s"
}

# Ziegelei (0.45, Main.MpBrickworks45): Anna's workers burn bricks with sticks and take a hammer; a late joiner sees the fuel order.
function Test-Brickworks45([string]$name, [string]$label, [string]$late) {
    $s = Get-Line $name '^\[mp\] brickworks45: '
    Add-Result 'brickworks45' "$label's Ziegelei burns bricks for the stockpile, a worker takes the hammer (0.45)" ([bool]("$s" -match 'ok=True')) "$s"
    $id = if ("$s" -match 'kiln #(\d+):') { $Matches[1] } else { 'x' }
    $l = Get-Line $late "^\[mp\] smelt[=~] #$id building\.brickworks order=sticks,coal,charcoal,wood"
    Add-Result 'brickworks45' 'a player who joins later gets its fuel order (0.45)' ([bool]$l) "$l"
}

# Required power (0.46, Main.MpPower46 / MpWatchPower46): a bench that needs 40 kW stands still, the Kraftwerk supplies it, switched off it stops.
function Test-Power46([string]$name, [string]$label, [string]$other) {
    $s = Get-Line $name '^\[mp\] power46: '
    Add-Result 'power46' "$label's building without power stands still with a sign, a Kraftwerk supplies it (0.46)" ([bool]("$s" -match 'ok=True')) "$s"
    $id = if ("$s" -match '#(\d+) stands still') { $Matches[1] } else { 'x' }
    $on = Get-Line $other "^\[mp\] power46~ #$id building\.deco_bench power=1\.00 draws=True"
    Add-Result 'power46' 'a player who joins later sees it powered (0.46)' ([bool]$on) "$on"
}

# Fabrik (0.46, Main.MpFactory46): Anna chooses steel, a coil is refused before the Elektrozeit; a late joiner sees the choice.
function Test-Factory46([string]$name, [string]$label, [string]$late) {
    $s = Get-Line $name '^\[mp\] factory46: '
    Add-Result 'factory46' "$label's Fabrik makes the chosen steel, coils are refused before their age (0.46)" ([bool]("$s" -match 'ok=True')) "$s"
    $id = if ("$s" -match 'hall #(\d+):') { $Matches[1] } else { 'x' }
    $l = Get-Line $late "^\[mp\] smelt[=~] #$id building\.factory .*product=item\.steel"
    Add-Result 'factory46' 'a player who joins later sees what it makes (0.46)' ([bool]$l) "$l"
}

# Schmelze (0.39, Main.MpSmelt39 / MpWatchSmelt39): Anna changes the fuel order, switches coal off and sets the wood reserve;
# her worker smelts with sticks; another player and one who joins later see the settings, the server saves them.
function Test-Smelt39([string]$name, [string]$label, [string[]]$others, [string]$late, $world) {
    $s = Get-Line $name '^\[mp\] smelt39: '
    Add-Result 'smelt39' "$label's smelter follows her fuel order and brings iron bars to the stockpile (0.39)" ([bool]("$s" -match 'ok=True')) "$s"
    $id = if ("$s" -match 'smelter #(\d+):') { $Matches[1] } else { 'x' }
    $want = "^\[mp\] smelt[=~] #$id building\.smelter order=sticks,coal,charcoal,wood off=item\.coal reserve=75"
    $seen = @($others | ForEach-Object { Get-Line $_ $want } | Where-Object { $_ })
    # Ben plays only 70 s: after many other groups he is gone before this step; then only the late joiner below counts.
    $there = @($others | ForEach-Object { Get-Line $_ "^\[mp\] building\+ #$id building\.smelter" } | Where-Object { $_ }).Count -gt 0
    if ($there -or $seen.Count -gt 0) {
        Add-Result 'smelt39' "another player sees the changed fuel order, the switched-off coal and the reserve live (0.39)" ($seen.Count -gt 0) "$($seen | Select-Object -First 1)"
    } elseif ($script:OnlyKeys -contains 'smelt39') { Write-Host 'smelt39: Ben left before the step, live view not checked' }
    $l = Get-Line $late $want
    Add-Result 'smelt39' 'a player who joins later gets the fuel order (0.39)' ([bool]$l) "$l"
    $file = if ($world) { Join-Path $world.FullName 'entities/buildings.json' } else { '' }
    $json = if ($file -and (Test-Path $file)) { [IO.File]::ReadAllText($file) } else { '' }
    $saved = $json -match '"FuelOrder"\s*:\s*\[\s*"item\.sticks"' -and $json -match '"WoodReserve"\s*:\s*75'
    Add-Result 'smelt39' 'the server saves fuel order and reserve (0.39)' ([bool]$saved) "$file"
}

# Economy (0.40, Main.MpEconomy40 / MpWatchEconomy40): Anna's workers tear a house down and carry its wood to the store, her
# backpack stays as it is; fuels of a steam engine; one collective order for mills: some start, the others wait.
function Test-Economy40([string]$name, [string]$label, [string[]]$others, [string]$late, $world) {
    $goods = Get-Line $name '^\[mp\] economy40: house'
    Add-Result 'economy40' "$label's workers tear a house down and bring the wood to the store, nothing jumps into her backpack (0.40)" ([bool]("$goods" -match 'ok=True')) "$goods"
    $fuel = Get-Line $name '^\[mp\] economy40: steam engine'
    Add-Result 'economy40' "$label sets fuel order, switch and reserve of a steam engine (0.40)" ([bool]("$fuel" -match 'ok=True')) "$fuel"
    $many = Get-Line $name '^\[mp\] economy40: refused'
    Add-Result 'economy40' "$label orders many upgrades at once: research needed, paid by the store, the rest waits (0.40)" ([bool]("$many" -match 'ok=True')) "$many"
    $l1 = Get-Line $late '^\[mp\] economy40[=~] #\d+ engine order=sticks,coal,charcoal,wood off=item\.coal reserve=125'
    $l2 = Get-Line $late '^\[mp\] economy40[=~] #\d+ mill upgrade=True waits=True'
    # 0.42: in a long shard the waiting ones get their turn before the late join (nobody builds the running ones:
    # CollectiveRules.StallSeconds, or more workers from later steps). Then the owner's last view has none waiting
    # and the late joiner / the save must show the released upgrades instead.
    $lastWait = @{}
    foreach ($l in @(Read-Log $name | Where-Object { $_ -match '^\[mp\] economy40~ #(\d+) mill upgrade=True waits=(True|False)' })) {
        if ("$l" -match '#(\d+) mill upgrade=True waits=(True|False)') { $lastWait[$Matches[1]] = $Matches[2] }
    }
    $released = $lastWait.Count -gt 0 -and -not ($lastWait.Values -contains 'True')
    if (-not $l2 -and $released) {
        $up = Get-Line $late '^\[mp\] economy40[=~] #\d+ mill upgrade=True waits=False'
        if ($up) { $l2 = "released before the join: $up" }
    }
    Add-Result 'economy40' 'a player who joins later sees the engine settings and the waiting upgrades (0.40)' ([bool]($l1 -and $l2)) "$l1 | $l2"
    $file = if ($world) { Join-Path $world.FullName 'entities/buildings.json' } else { '' }
    $json = if ($file -and (Test-Path $file)) { [IO.File]::ReadAllText($file) } else { '' }
    $saved = $json -match '"UpgradeQueue"\s*:\s*\d+'
    if (-not $saved -and $released) { $saved = $json -match '"building\.mill"[^{}]*"upgrade"\s*:\s*\d' } # the released upgrades are saved
    Add-Result 'economy40' 'the server saves the waiting upgrades (0.40)' ([bool]$saved) "$file"
}

# Biomes (Main.MpBiomes): a sapling planted in the savanna arrives as a slow umbrella tree, the desert refuses one.
function Test-Biomes([string]$name, [string]$label) {
    foreach ($pair in @(@('savanna', "$label plants in the savanna: an umbrella tree that grows at a quarter of the speed"),
                        @('desert', "the server refuses $label's sapling in the desert and says why"))) {
        $s = Get-Line $name ('^\[mp\] biomes: ' + $pair[0])
        Add-Result 'biomes' $pair[1] ([bool]("$s" -match 'ok=True')) "$s"
    }
}

# Fisher with boats (0.40, Main.MpFishing40 / MpWatchFisher40): refused inland, a trip at the coast, Rausholen at sea; the
# others of the team see the boat, the server saves it.
function Test-Fisher40([string]$name, [string]$label, [string[]]$others, $world) {
    foreach ($pair in @(@('refused inland', "the server refuses $label's fisher's hut inland (0.40)"), @('trip', "$label's fisher rows out, fishes and brings the fish home (0.40)"),
                        @('fetched out at sea', "$label fetches the fisher out at sea: he rows home first (0.40)"))) {
        $s = Get-Line $name ('^\[mp\] fisher40: ' + [regex]::Escape($pair[0]))
        Add-Result 'fisher40' $pair[1] ([bool]("$s" -match 'ok=True')) "$s"
    }
    $seen = @($others | ForEach-Object { Get-Line $_ '^\[mp\] fisher~ boat #\d+ home \d+ worker \d+ rowers 1' } | Where-Object { $_ })
    # Only if somebody was still in the game when the hut was placed (with many groups the others leave before).
    $there = @($others | Where-Object { Get-Line $_ '^\[mp\] building\+ #\d+ building\.fisher' }).Count -gt 0
    if ($seen.Count -gt 0 -or $there) { Add-Result 'fisher40' 'another player sees the fishing boat (0.40)' ($seen.Count -gt 0) "$($seen | Select-Object -First 1)" }
    $file = if ($world) { Join-Path $world.FullName 'entities/boats.json' } else { '' }
    $json = if ($file -and (Test-Path $file)) { [IO.File]::ReadAllText($file) } else { '' }
    Add-Result 'fisher40' "the server saves the fisher's boat (0.40)" ([bool]($json -match '"boat\.fishing"')) "$file"
}

# Entrances (0.39, Main.MpEntrances39): turned Schiessstand, Lager and Werkzeugmacher: the archer comes out at the gate,
# the toolmaker fetches at the store's front, works hidden inside and carries the tool to the store.
function Test-Entrances39([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] entrances39: '
    Add-Result 'entrances39' "$label's archer leaves a turned Schiessstand at its gate; a carrier brings the material, her toolmaker works inside, the carrier takes the tool to the store's front (0.39)" ([bool]("$s" -match 'ok=True')) "$s"
}

# Doors (Main.MpDoors): the server turns a tower's door away from a house and from a fence drawn past it, the guest sees it.
function Test-Doors([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] doors: '
    Add-Result 'doors' "$label's watchtower turns its door to a free side beside a house and again when a fence is drawn past it" ([bool]("$s" -match 'ok=True')) "$s"
}

# Hero movement (0.40, Main.MpHeroMove40): a way round a building from right beside it, a palisade line over the hero, a
# wolf running away, a jump off a wall walk; the server never sets the hero back.
function Test-HeroMove40([string]$name, [string]$label) {
    foreach ($part in @(@('path', 'walks round a building from right beside its wall'), @('stand', 'steps out of a wall line drawn over her, no gap'),
            @('chase', 'hits and kills a wolf that runs away'), @('jump', 'is held at the edge of a wall walk and jumps over it'))) {
        $s = Get-Line $name "^\[mp\] heromove40 $($part[0]): "
        Add-Result 'heromove40' "$label $($part[1]), without a correction by the server (0.40)" ([bool]("$s" -match 'ok=True')) "$s"
    }
}

function Test-Smith38([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] smith38: '
    Add-Result 'smith38' "$label's smith fetches wood, works hidden inside the Waffenschmiede and carries weapons out (0.38)" ([bool]("$s" -match 'ok=True')) "$s"
}

# Bigger buildings (0.37, Main.MpSizes37): the client places a house: the server and her mirror take the 4×4 footprint,
# a chest sent into its far corner is refused, the town centre is 6×6 with its model scaled ×1.5 on her side.
function Test-Sizes37([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] sizes37: '
    Add-Result 'sizes37' "$label sees the 0.37 sizes: her house is 4x4 on server and mirror, the town centre 6x6 with a scaled model (0.37)" ([bool]("$s" -match 'ok=True')) "$s"
}

# Item piles (0.40, Main.MpPiles40): piles next to each other become one on the server; the guest's mirror has one pile with
# all items, a pile farther away stays, and the piles are drawn.
function Test-Piles40([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] piles40: '
    Add-Result 'piles40' "$label sees piles merge into one with every item; a pile farther away stays (0.40)" ([bool]("$s" -match 'ok=True')) "$s"
}

# Sizes and prices (0.39, Main.MpSizes39): Kriegsakademie 6x6 and Holzfaellerhuette 4x4 in the client's mirror, a house costs
# 30 wood and the cancelled site gives them back, the free town centre keeps the old refund.
function Test-Sizes39([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] sizes39: '
    Add-Result 'sizes39' "$label sees the academy 6x6 and the hut 4x4; a house costs 30 wood and a cancelled site gives it back (0.39)" ([bool]("$s" -match 'ok=True')) "$s"
}

# Mine body (0.38, Main.MpMine38): the client places a mine at a rock wall; a worker ordered into its rock fill (or footprint)
# is kept out by the server's path search, her hero by her obstacles (WASD and click).
function Test-Mine38([string]$name, [string]$label) {
    $s = Get-Line $name '^\[mp\] mine38: '
    Add-Result 'mine38' "$label's mine body is solid: a worker sent into the rock fill and her hero stay out (0.38)" ([bool]("$s" -match 'ok=True')) "$s"
}

# Weapons and hero gear (0.34, Main.MpWeapons): the client researches "Waffenhandwerk", places a Waffenwerkbank, crafts a
# sword, a bow and arrows there and takes them out; equips and unequips through the server (the gear comes back with the
# inventory sync); every bow shot at a wolf takes one arrow; a Krieger pays a sword from the stockpile, cancelling refunds it.
# 0.36 (Main.MpEconomy36): forester priority and switched-off saplings, store upgrade with reserved materials, handcraft ingredients.
function Test-Economy36([string]$name, [string]$label) {
    foreach ($pair in @(@('settings', "$label sets a forester to priority Hoch and switches conifer saplings off (synced with the building)"),
                        @('store', "$label upgrades the town centre's Lagerplatz: paid from the stockpile, the material is on site at once (0.39), then level 1"),
                        @('craft', "$label's handcraft takes the ingredients at the start and gives them back on cancel"))) {
        $s = Get-Line $name ('^\[mp\] economy36: ' + [regex]::Escape($pair[0]))
        Add-Result 'economy' "$($pair[1]) (0.36)" ([bool]("$s" -match 'ok=True')) "$s"
    }
    $f = Get-Line $name '^\[mp\] economy36: failed'
    if ($f) { Add-Result 'economy' "$label's economy36 step did not fail" $false "$f" }
}

# Work orders (Main.MpWorkOrders): a worker sent to a woodcutter hut is employed, one sent to a house answers with the reason.
function Test-WorkOrders([string]$name, [string]$label) {
    $a = Get-Line $name '^\[mp\] workorders: '
    Add-Result 'workorders' "$label sends workers to a woodcutter hut (employed) and to a house (the reason at the spot and over the worker)" ([bool]("$a" -match 'ok=True')) "$a"
}

# Materials (0.39, Main.MpMaterials39): an archer's bow comes out of the client's backpack (the equipped one stays); a worker
# with stone in his hands sent to a site puts the load away first, then builds. The host logs both as its authority sees them.
function Test-Materials39([string]$name, [string]$label, [string]$observer, [string]$observerLabel) {
    $a = Get-Line $name '^\[mp\] materials39: archer'
    Add-Result 'materials39' "$label pays an archer's bow from the backpack, the equipped bow stays (0.39)" ([bool]("$a" -match 'ok=True')) "$a"
    $b = Get-Line $name '^\[mp\] materials39: builder'
    Add-Result 'materials39' "$label sends a worker with a full load to a site: load away first, then he builds (0.39)" ([bool]("$b" -match 'ok=True')) "$b"
    $f = Get-Line $name '^\[mp\] materials39: failed'
    if ($f) { Add-Result 'materials39' "$label's materials39 step did not fail" $false "$f" }
    if (-not $observer) { return }
    $pay = Get-Line $observer '^\[mp\] materials39-host: player #\d+ paid 1 item\.bow from the backpack'
    Add-Result 'materials39' "$observerLabel sees ${label}'s backpack pay the bow (0.39)" ([bool]$pay) "$pay"
    $un = if ("$b" -match 'builder #(\d+) ') { Get-Line $observer "^\[mp\] materials39-host: builder #$($Matches[1]) unloaded" } else { $null }
    Add-Result 'materials39' "$observerLabel sees ${label}'s builder put the load away (0.39)" ([bool]$un) "$un"
}

function Test-Weapons([string]$name, [string]$label) {
    foreach ($pair in @(@('research unlocked', "$label researches Waffenhandwerk and places a Waffenwerkbank"),
                        @('bench #', "$label crafts a sword, a bow and arrows at the bench and takes them out"),
                        @('equip sword', "$label equips and unequips through the server; the gear comes back with the sync"),
                        @('bow against wolf', "$label shoots a wolf with the bow, one arrow per shot"),
                        @('Krieger at', "$label trains a Krieger for a sword from the stockpile; cancelling refunds it"))) {
        $s = Get-Line $name ('^\[mp\] weapons: ' + [regex]::Escape($pair[0]))
        Add-Result 'weapons' "$($pair[1]) (0.34)" ([bool]("$s" -match 'ok=True')) "$s"
    }
    $f = Get-Line $name '^\[mp\] weapons: failed'
    if ($f) { Add-Result 'weapons' "$label's weapons step did not fail" $false "$f" }
}

# Stockpile (0.32, Main.MpStockTabs): the client takes apples out, puts one back with Ctrl+click and the rest with
# Shift+click on the inventory slot (VillageDepositCommand with a slot); caps per food item, no Nahrung cap. The
# observer sees the apples arrive in the stockpile.
function Test-StockTabs([string]$name, [string]$label, [string[]]$observers, [string]$observerLabel) {
    $u = Get-Line $name '^\[mp\] stocktabs: '
    Add-Result 'stocktabs' "$label deposits single inventory slots (Ctrl+click one item, Shift+click the stack); caps per food item" ([bool]("$u" -match 'ok=True')) "$u"
    if (-not $observers) { return }
    if ("$u" -match '-> item\.apple=(\d+) ') {
        $after = $Matches[1]
        $seen = $observers | ForEach-Object { Get-Line $_ "^\[mp\] village[=~] .*item\.apple=$after " } | Where-Object { $_ } | Select-Object -First 1
        Add-Result 'stocktabs' "$observerLabel sees ${label}'s apples arrive in the stockpile" ([bool]$seen) "$seen"
    } else { Add-Result 'stocktabs' "$observerLabel sees ${label}'s apples arrive in the stockpile" $false "no stocktabs line: $u" }
}

# Power poles and industry (0.16, Main.MpIndustry / MpWatchIndustry): the client places a sawmill, a steam engine and a
# pole between them; workers stoke and saw; the mirror shows the engine running and the sawmill at full power (network
# line from the mirror). The observer sees both powered (a later joiner: the engine and the sawmill with the snapshot).
function Test-Industry([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater) {
    $u = Get-Line $name '^\[mp\] industry: '
    Add-Result 'industry' "$label powers a sawmill with a steam engine through a pole" ([bool]("$u" -match 'ok=True')) "$u"
    if (-not $observer) { return }
    if ("$u" -match 'engine #(\d+) .*sawmill #(\d+) ') {
        $eid = $Matches[1]; $sid = $Matches[2]
        if ($JoinedLater) {
            $e = Get-Line $observer "^\[mp\] industry[=~] #$eid building\.steam_engine "
            $s = Get-Line $observer "^\[mp\] industry[=~] #$sid building\.sawmill "
            Add-Result 'industry' "$observerLabel gets ${label}'s steam engine and sawmill with the snapshot" ([bool]$e -and [bool]$s) "$e | $s"
        } else {
            $e = Get-Line $observer "^\[mp\] industry[=~] #$eid building\.steam_engine power=1\.00"
            $s = Get-Line $observer "^\[mp\] industry[=~] #$sid building\.sawmill power=1\.00"
            Add-Result 'industry' "$observerLabel sees ${label}'s steam engine running and the sawmill powered" ([bool]$e -and [bool]$s) "$e | $s"
        }
    } else { Add-Result 'industry' "$observerLabel sees ${label}'s powered sawmill" $false "no industry line: $u" }
}

# 0.38 real caves (Main.MpCaveHash38): every game builds the rock mesh and the decoration of the first cave from its own
# world seed; host and client must get the same hashes (nothing of the shape is sent or saved).
function Test-Caves38([string]$a, [string]$aLabel, [string]$b, [string]$bLabel) {
    $la = Get-Line $a '^\[mp\] cave38: hash'
    $lb = Get-Line $b '^\[mp\] cave38: hash'
    $same = $false
    if ("$la" -match 'mesh=(\w+) tris=(\d+) deco=(\w+)') {
        $ka = "$($Matches[1]) $($Matches[2]) $($Matches[3])"
        if ("$lb" -match 'mesh=(\w+) tris=(\d+) deco=(\w+)') { $same = $ka -eq "$($Matches[1]) $($Matches[2]) $($Matches[3])" }
    }
    Add-Result 'caves38' "$aLabel and $bLabel build the same cave mesh and decoration from the seed (hash)" ($same -and [bool]("$la" -match 'ok=True') -and [bool]("$lb" -match 'ok=True')) "$la | $lb"
}

# Cave fight (0.40, Main.MpCaveFight40): $name fights the boss as a client of $authority.
function Test-CaveFight40([string]$name, [string]$label) {
    $at = Get-Line $name '^\[mp\] cavefight40: attacks'
    Add-Result 'cavefight40' "$label sees both special attacks of the boss with name, shape and time; the damage fits the drawn area" ([bool]("$at" -match 'ok=True')) "$at"
    $ab = Get-Line $name '^\[mp\] cavefight40: ability'
    Add-Result 'cavefight40' "$label uses Wirbelschlag with key 2 in the cave against the boss (server hits him, cooldown told)" ([bool]("$ab" -match 'ok=True')) "$ab"
    $me = Get-Line $name '^\[mp\] cavefight40: meal'
    Add-Result 'cavefight40' "$label eats: the server's meal buff reaches the HUD and heals" ([bool]("$me" -match 'ok=True')) "$me"
}

# Caves (0.16, Main.MpCaves / MpWatchCaves): $name resets the nearest cave, stands at its entrance, enters (the authority
# moves the hero and wakes the monsters), kills the boss (the slam is telegraphed), opens the chest and leaves through
# the exit; the observer sees the cave cleared live or (joining later) with the snapshot; the server saves caves.json.
function Test-Caves([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater, $World) {
    $at = Get-Line $name '^\[mp\] cave: at entrance'
    Add-Result 'caves' "$label stands at a cave entrance (debug teleport through the authority)" ([bool]("$at" -match 'ok=True')) "$at"
    $en = Get-Line $name '^\[mp\] cave: entered'
    Add-Result 'caves' "$label enters the cave: the authority moves the hero inside, the monsters arrive" ([bool]("$en" -match 'ok=True')) "$en"
    $bo = Get-Line $name '^\[mp\] cave: boss'
    Add-Result 'caves' "$label sees the boss's slam telegraph and kills the boss: the cave is cleared, the chest fills" ([bool]("$bo" -match 'ok=True')) "$bo"
    $ch = Get-Line $name '^\[mp\] cave: chest'
    Add-Result 'caves' "$label opens the chest into the inventory" ([bool]("$ch" -match 'ok=True')) "$ch"
    $lf = Get-Line $name '^\[mp\] cave: left'
    Add-Result 'caves' "$label leaves through the exit and stands at the entrance again (no corrections, level 0)" ([bool]("$lf" -match 'ok=True')) "$lf"
    # 0.34: first person is mandatory in caves; the cave minimap shows only what this player explored (CaveMapEvent).
    $vw = Get-Line $name '^\[mp\] cave: view'
    Add-Result 'caves' "$label is in first person inside (own figure hidden only for himself) and gets his cave map from the authority" ([bool]("$vw" -match 'ok=True')) "$vw"
    $xp = Get-Line $name '^\[mp\] cave: explored'
    Add-Result 'caves' "$label explores more of the cave while walking; outside the normal camera is back" ([bool]("$xp" -match 'ok=True')) "$xp"
    if ("$at" -match 'entrance #(\d+) ') {
        $cid = $Matches[1]
        if ($observer) {
            $pat = if ($JoinedLater) { "^\[mp\] cave= #$cid visited=True cleared=True .*chest=0 looted=True" } else { "^\[mp\] cave~ #$cid visited=True cleared=True .*chest=0 looted=True" }
            $seen = Get-Line $observer $pat
            $how = if ($JoinedLater) { 'with the snapshot' } else { 'live' }
            Add-Result 'caves' "$observerLabel gets ${label}'s cleared and looted cave $how" ([bool]$seen) "$seen"
            $leak = Get-Line $observer "^\[mp\] cavemap~ #$cid "
            Add-Result 'caves' "$observerLabel never gets ${label}'s cave map (explored cells are per player)" (-not $leak) "$leak"
        }
        if ($World) {
            $cfile = Join-Path $World.FullName 'entities/caves.json'
            $cjson = if (Test-Path $cfile) { Get-Content $cfile -Raw } else { '' }
            Add-Result 'caves' 'server saves the cave states (entities/caves.json)' ([bool]($cjson -match '"cleared":\s*true')) "$cfile"
            Add-Result 'caves' 'server saves the explored cave cells per player (entities/caves.json "maps")' ([bool]($cjson -match '"maps":\s*\[' -and $cjson -match ('"cave":\s*' + $cid + '\b'))) "$cfile"
        }
    } else { Add-Result 'caves' "$observerLabel sees ${label}'s cave" $false "no entrance line: $at" }
}

# NPC factions (0.17, Main.MpFactions / MpWatchFactions): $name is taken to the nearest peaceful settlement, the visit is
# registered and one offer is traded from the team's stockpile; the observer sees the trade and the new relation live or
# (joining later) with the snapshot, and a late joiner gets every settlement; the server saves factions.json.
function Test-Factions([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [switch]$JoinedLater, $World, [string]$authority) {
    $at = Get-Line $name '^\[mp\] factions: at settlement'
    Add-Result 'factions' "$label visits an NPC settlement (debug teleport through the authority, first contact)" ([bool]("$at" -match 'ok=True')) "$at"
    $tr = Get-Line $name '^\[mp\] factions: trade'
    Add-Result 'factions' "$label trades with the settlement from the stockpile; the relation rises" ([bool]("$tr" -match 'ok=True')) "$tr"
    $hm = Get-Line $name '^\[mp\] factions: home'
    Add-Result 'factions' "$label is back at the town centre (level 0)" ([bool]("$hm" -match 'ok=True')) "$hm"
    if ("$tr" -match 'trade #(\d+) trades=(\d+) relation=(\S+)') {
        $fid = $Matches[1]; $trades = $Matches[2]; $rel = [regex]::Escape($Matches[3])
        if ($observer) {
            if ($JoinedLater) {
                $seen = Get-Line $observer "^\[mp\] faction= #$fid .* trades=$trades .*contacted=1 "
                Add-Result 'factions' "$observerLabel gets ${label}'s trade and contact with the snapshot" ([bool]$seen) "$seen"
            } else {
                $seen = Get-Line $observer "^\[mp\] faction~ #$fid .* trades=$trades relation=$rel "
                Add-Result 'factions' "$observerLabel sees ${label}'s trade and the new relation live" ([bool]$seen) "$seen"
            }
        }
        if ($World) {
            $file = Join-Path $World.FullName 'entities/factions.json'
            $json = if (Test-Path $file) { Get-Content $file -Raw -Encoding UTF8 } else { '' }
            Add-Result 'factions' 'server saves the factions (entities/factions.json)' ([bool]($json -match '"trades":\s*[1-9]')) "$file"
        }
    } else { Add-Result 'factions' "$observerLabel sees ${label}'s trade" $false "no trade line: $tr" }
    if ($observer -and $authority) {
        # Every settlement of the authority arrives at the observer (same places from the seed, states from the server).
        $srv = @(Read-Log $authority | Where-Object { $_ -match "^\[faction\] #\d+ '" } | ForEach-Object { if ($_ -match "^\[faction\] (#\d+ '[^']*' \S+ at \(\S+ \S+\))") { $Matches[1] } })
        $obs = @(Read-Log $observer | Where-Object { $_ -match '^\[mp\] faction= #' } | ForEach-Object { if ($_ -match "^\[mp\] faction= (#\d+ '[^']*' \S+ at \(\S+ \S+\))") { $Matches[1] } })
        $same = $srv.Count -ge 3 -and (($srv -join '|') -eq (($obs | Select-Object -First $srv.Count) -join '|'))
        Add-Result 'factions' "$observerLabel sees every settlement of the world ($($srv.Count))" $same "server: $($srv -join ', ') | ${observerLabel}: $($obs -join ', ')"
    }
}

# Runes (0.16, Main.MpRunes): the client gets runes (debug grant), the server refuses a non-rune, three runes are socketed,
# the totals the server sent equal the client's own window, one rune is taken out again. The authority (dedicated server or
# host) logs the client's final slots; the dedicated server saves them in entities/heroes.json.
function Test-Runes([string]$name, [string]$label, [string]$authority, [string]$authorityLabel, $World) {
    $r = Get-Line $name '^\[mp\] runes: '
    Add-Result 'runes' "$label sockets runes (server checks them); server totals equal her character window" ([bool]("$r" -match 'ok=True')) "$r"
    if ("$r" -match 'netid=#(\d+) .* slots=(\S+)') {
        $id = $Matches[1]; $slots = [regex]::Escape($Matches[2])
        $s = Get-Line $authority "^\[runes\] #$id slots=$slots "
        Add-Result 'runes' "$authorityLabel keeps ${label}'s rune slots" ([bool]$s) "$s"
    } else { Add-Result 'runes' "$authorityLabel keeps ${label}'s rune slots" $false "no runes line: $r" }
    if ($World) {
        $file = Join-Path $World.FullName 'entities/heroes.json'
        Add-Result 'runes' 'server saves the rune slots per player (entities/heroes.json)' ([bool]((Test-Path $file) -and ((Get-Content $file -Raw) -match 'item\.rune_strength'))) "$file"
    }
}

# Hero progression (0.16, Main.MpHeroSkills): the server refuses a node without points, the client reaches level 4 (debug
# experience), learns two Sammler nodes and wears a Fellkappe through commands; Wirbelschlag (not learned) is refused; the
# totals the server sent equal the client's own. The authority logs the client's progress; the dedicated server saves it.
function Test-HeroSkills([string]$name, [string]$label, [string]$authority, [string]$authorityLabel, $World) {
    $r = Get-Line $name '^\[mp\] heroskills: '
    Add-Result 'heroskills' "$label learns skills and wears equipment (server checks them); server totals equal her own" ([bool]("$r" -match 'ok=True')) "$r"
    if ("$r" -match 'netid=#(\d+) .* (level=\d+ xp=\d+ points=\d+ skills=\S+ equip=\S+)') {
        $id = $Matches[1]; $state = [regex]::Escape($Matches[2])
        $s = Get-Line $authority "^\[skills\] #$id $state"
        Add-Result 'heroskills' "$authorityLabel keeps ${label}'s level, skills and equipment" ([bool]$s) "$s"
    } else { Add-Result 'heroskills' "$authorityLabel keeps ${label}'s level, skills and equipment" $false "no heroskills line: $r" }
    if ($World) {
        $file = Join-Path $World.FullName 'entities/heroes.json'
        Add-Result 'heroskills' 'server saves experience, skills and equipment per player (entities/heroes.json)' ([bool]((Test-Path $file) -and ((Get-Content $file -Raw) -match 'gatherer\.lumber') -and ((Get-Content $file -Raw) -match 'item\.hide_cap'))) "$file"
    }
}

# 0.34 UI (Main.MpUi34): the client learns Zaehigkeit (toughness); the maximum health its vitals show is the server's "Leben" total (120),
# 100 again after the reset.
function Test-Ui34([string]$name, [string]$label) {
    $r = Get-Line $name '^\[mp\] ui34: '
    Add-Result 'ui34' "${label}'s vitals show the server's maximum health (Leben 120 with Zaehigkeit (toughness), 100 after the reset)" ([bool]("$r" -match 'ok=True')) "$r"
}

# World events (0.17, Main.MpWorldEvents / MpEventsHost / MpWatchWorldEvents): $name fires "Wolfsspuren" (debug), sees the
# question on her event card and answers it first; the follow-up (made due by debug) brings two wolves, the reward follows
# once they are removed. The authority logs the decision; the observer sees question, decision and follow-up live (the
# host also answers late and is refused) or (joining later) gets the chain with the snapshot; the server saves the state.
function Test-WorldEvents([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [string]$authority, [switch]$JoinedLater, [switch]$HostLate, $World) {
    $q = Get-Line $name '^\[mp\] events: question'
    Add-Result 'events' "$label sees the question on her event card" ([bool]("$q" -match 'ok=True')) "$q"
    $an = Get-Line $name '^\[mp\] events: answered'
    Add-Result 'events' "$label answers first: her answer counts" ([bool]("$an" -match 'ok=True')) "$an"
    $fu = Get-Line $name '^\[mp\] events: follow-up'
    Add-Result 'events' "$label sees the follow-up of her answer (wolves near the village)" ([bool]("$fu" -match 'ok=True')) "$fu"
    $rw = Get-Line $name '^\[mp\] events: reward'
    Add-Result 'events' "$label sees the reward once the wolves are gone (3 steps in the chain)" ([bool]("$rw" -match 'ok=True')) "$rw"
    if ("$q" -match 'question #(\d+) chain #(\d+)' -and "$an" -match 'by #(\d+) self') {
        $null = "$q" -match 'question #(\d+) chain #(\d+)'; $qid = $Matches[1]; $chain = $Matches[2]
        $null = "$an" -match 'by #(\d+) self'; $by = $Matches[1]
        $dec = Get-Line $authority "^\[events\] decided #$qid event\.wolf_tracks option 0 by #$by"
        Add-Result 'events' "the authority takes ${label}'s answer" ([bool]$dec) "$dec"
        if ($JoinedLater) {
            $s1 = Get-Line $observer "^\[mp\] event= #$qid event\.wolf_tracks chain #$chain open=False chosen=0 by=#$by"
            $s2 = Get-Line $observer "^\[mp\] event= #\d+ event\.wolf_attack_small chain #$chain "
            $s3 = Get-Line $observer "^\[mp\] event= #\d+ event\.wolf_reward chain #$chain "
            Add-Result 'events' "$observerLabel gets ${label}'s answered question and its follow-ups with the snapshot" ([bool]$s1 -and [bool]$s2 -and [bool]$s3) "$s1 | $s2 | $s3"
        } else {
            $o1 = Get-Line $observer "^\[mp\] event~ #$qid event\.wolf_tracks chain #$chain open=True "
            $o2 = Get-Line $observer "^\[mp\] event~ #$qid event\.wolf_tracks chain #$chain open=False chosen=0 by=#$by"
            $o3 = Get-Line $observer "^\[mp\] event~ #\d+ event\.wolf_attack_small chain #$chain "
            Add-Result 'events' "$observerLabel sees the question, ${label}'s decision and the follow-up live" ([bool]$o1 -and [bool]$o2 -and [bool]$o3) "$o1 | $o2 | $o3"
        }
        if ($HostLate) {
            $late = Get-Line $observer '^\[mp\] events-host: late answer refused'
            $ign = Get-Line $authority "^\[events\] answer of #\d+ to #$qid event\.wolf_tracks ignored"
            Add-Result 'events' "$observerLabel answers too late: refused, ${label}'s answer stays" ([bool]("$late" -match 'ok=True') -and [bool]$ign) "$late | $ign"
        }
    } else { Add-Result 'events' "the authority takes ${label}'s answer" $false "no question/answer line: $q | $an" }
    if ($World) {
        $file = Join-Path $World.FullName 'entities/worldevents.json'
        Add-Result 'events' 'server saves the event state (entities/worldevents.json)' ([bool]((Test-Path $file) -and ((Get-Content $file -Raw) -match 'event\.wolf_reward'))) "$file"
    }
}

# Seasons and weather level 2 (0.19, Main.MpSeasons / MpWatchSeasons): $name jumps to winter with snowfall (debug), sees it
# on her clock with the forecast, lets lightning strike near her hero and restores the time. The authority logs the same
# season, weather and forecast and the strike; the observer sees winter, snow, the same forecast and the flash live or
# (joining later) gets the authority's season, season length and forecast with the snapshot; the server saves the season.
function Test-Seasons([string]$name, [string]$label, [string]$observer, [string]$observerLabel, [string]$authority, [switch]$JoinedLater, $World, [string]$rampPeer) {
    $w = Get-Line $name '^\[mp\] seasons: winter'
    Add-Result 'seasons' "$label jumps to winter with snowfall: her clock, season display and forecast show it" ([bool]("$w" -match 'ok=True')) "$w"
    $lt = Get-Line $name '^\[mp\] seasons: lightning'
    Add-Result 'seasons' "$label sees the lightning strike near her hero" ([bool]("$lt" -match 'ok=True')) "$lt"
    $rs = Get-Line $name '^\[mp\] seasons: restored'
    Add-Result 'seasons' "$label restores season and weather" ([bool]("$rs" -match 'ok=True')) "$rs"
    $fc = if ("$w" -match 'winter day=(\d+) days=(\d+) weather=snow forecast=(\S+)') { $Matches[3] } else { '?' }
    $aw = Get-Line $authority "^\[seasons\] debug weather: winter day=\d+ days=\d+ weather=snow forecast=$fc "
    Add-Result 'seasons' 'the authority has the same season, weather and forecast' ([bool]$aw) "client forecast $fc | $aw"
    $al = Get-Line $authority '^\[seasons\] lightning at \(\S+, \S+\) tree='
    Add-Result 'seasons' 'the authority lets lightning strike a tree' ([bool]$al) "$al"
    # 0.31: a storm comes gradually (debug "weather-ramp", like an event); a role that saw it live ($observer, $authority or
    # $rampPeer: a client joining later misses it; 0.33: the dedicated server logs its own clock's ramp with --log-time,
    # Main.ServerWatchWeatherRamp) has the same mix after 5 s.
    $sr = Get-Line $name '^\[mp\] seasons: storm ramp: '
    Add-Result 'seasons' "$label lets a storm come gradually: clouds first, hardly any storm after 6 s" ([bool]("$sr" -match 'ok=True')) "$sr"
    $sh = Get-Line $name '^\[mp\] seasons: storm ramp hud: '
    Add-Result 'seasons' "$label's clock shows the coming storm as it looks ('... - Gewitter zieht auf', not yet 'Gewitter')" ([bool]("$sh" -match 'ok=True')) "$sh"
    $mine = Get-Line $name '^\[mp\] weather-ramp@5 to=Storm '
    $other = @($observer, $authority, $rampPeer) | Where-Object { $_ } | ForEach-Object { Get-Line $_ '^\[mp\] weather-ramp@5 to=Storm ' } | Where-Object { $_ } | Select-Object -First 1
    $same = $false
    if ("$mine" -match 'clouds=(\S+) storm=(\S+)') {
        $c1 = [double]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture); $s1 = [double]::Parse($Matches[2], [Globalization.CultureInfo]::InvariantCulture)
        if ("$other" -match 'clouds=(\S+) storm=(\S+)') {
            $c2 = [double]::Parse($Matches[1], [Globalization.CultureInfo]::InvariantCulture); $s2 = [double]::Parse($Matches[2], [Globalization.CultureInfo]::InvariantCulture)
            $same = ([Math]::Abs($c1 - $c2) -lt 0.06) -and ([Math]::Abs($s1 - $s2) -lt 0.06)
            # 0.33: and the same seen weather (both still clouds, not yet the storm)
            $sw1 = if ("$mine" -match 'shown=(\S+)') { $Matches[1] } else { '' }
            $sw2 = if ("$other" -match 'shown=(\S+)') { $Matches[1] } else { $sw1 }
            $same = $same -and ($sw1 -eq $sw2) -and ($sw1 -ne 'storm')
        }
    }
    if ($other) {
        Add-Result 'seasons' "the storm ramp runs the same on $label's client and another role (mix after 5 s)" $same "$mine | $other"
    } else {
        # 0.32: in the dedicated-server scenario no other role sees the ramp live (Ben has left, the server logs none).
        Write-Host "SKIP [seasons] storm ramp comparison for ${label}: no role saw it live | $mine"
    }
    if ($JoinedLater) {
        $o = Get-Line $observer '^\[mp\] season= '
        $ok = $false; $ref = ''
        if ("$o" -match 'season= (\S+) day=(\d+) days=(\d+) weather=\S+ forecast=(\S+)') {
            $os = $Matches[1]; $od = $Matches[2]; $odays = $Matches[3]; $of = $Matches[4]
            $ref = Get-Line $authority "^\[mp\] time: day=$od .* season=$os days=$odays forecast=$of"
            $ok = [bool]$ref
        }
        Add-Result 'seasons' "$observerLabel gets the season, season length and forecast with the snapshot" $ok "$o | authority: $ref"
    } else {
        $os = Get-Line $observer "^\[mp\] season~ winter day=\d+ days=\d+ weather=snow forecast=$fc .*forced=snow"
        Add-Result 'seasons' "$observerLabel sees winter, snowfall and the same forecast live" ([bool]$os) "$os"
        $ol = Get-Line $observer '^\[mp\] lightning~ at'
        Add-Result 'seasons' "$observerLabel sees the lightning flash" ([bool]$ol) "$ol"
    }
    if ($World) {
        $file = Join-Path $World.FullName 'metadata.json'
        Add-Result 'seasons' 'the world saves its season (metadata.json "Season")' ([bool]((Test-Path $file) -and ((Get-Content $file -Raw) -match '"Season"\s*:\s*"(spring|summer|autumn|winter)"'))) "$file"
    }
}

# 0.36 playtest H (Main.MpPlaytest36H): $name's store history is refused without "Lagerbuch" and with it she gets the
# series of her wood stock (only she); "Arbeiter: Wiederholen" counts as given in the level-2 world; an early raid of the hostile clan
# sends one scout (the authority logs "scout=True").
function Test-Playtest36H([string]$name, [string]$label, [string]$authority) {
    $r = Get-Line $name '^\[mp\] playtest36h: '
    Add-Result 'playtesth' "$label gets the store history only with Lagerbuch, sees the worker ladder and the early scout" ([bool]("$r" -match 'ok=True')) "$r"
    $sc = Get-Line $authority '^\[faction\] #\d+ raid: team \d+ came 1 at .*: 1 Banditensp\S{1,2}her$'
    Add-Result 'playtesth' "the authority sends one scout as the early raid" ([bool]$sc) "$sc"
}

# Research perks (0.34, Main.MpResearchPerks, GameAuthority.ResearchPerks.cs): $name's clock has no forecast without "Wetterkunde"
# and one with it; without "Gedankenlenkung" the authority refuses a building ~40 m away, with it the authority places it and
# lets her tear it down from there; both techs are granted and taken on the authority for her team (debug) and restored.
function Test-ResearchPerks([string]$name, [string]$label, [string]$authority) {
    $fc = Get-Line $name '^\[mp\] perks: forecast '
    Add-Result 'perks' "$label's clock shows the forecast only with Wetterkunde" ([bool]("$fc" -match 'ok=True')) "$fc"
    $fb = Get-Line $name '^\[mp\] perks: far build '
    Add-Result 'perks' "the authority refuses $label's far building without Gedankenlenkung, places and tears it down with it" ([bool]("$fb" -match 'ok=True')) "$fb"
    $rs = Get-Line $name '^\[mp\] perks: restored '
    Add-Result 'perks' "$label's research perks are restored" ([bool]("$rs" -match 'ok=True')) "$rs"
    $team = if ("$fb" -match 'team=(\d+)') { $Matches[1] } else { '\d+' }
    $on = Get-Line $authority "^\[perks\] debug #\d+ team $team tech\.mind_control=True"
    $off = Get-Line $authority "^\[perks\] debug #\d+ team $team tech\.weather_lore=True"
    Add-Result 'perks' "the authority grants the techs to $label's team" ([bool]$on -and [bool]$off) "$on | $off"
}

# Interest management (0.20, Main.MpInterest, NetInterest.cs): the dedicated server drops a pile and fells a tree ~3 km from
# Anna (outside her interest area): she must not get them; jumping there brings the area with both; back home it is
# forgotten; the changes made meanwhile (pile taken, new pile, tree standing again) arrive fresh on the second visit.
function Test-Interest([string]$name, [string]$label, [string]$authority) {
    $wl = Get-Line $authority "^\[server\] welcome '$label' #\d+: \d+ bytes, \d+ regions"
    Add-Result 'interest' "$label's Welcome holds only her interest area" ([bool]("$wl" -match ', ([1-9]\d*) regions')) "$wl"
    $far = Get-Line $name '^\[mp\] interest: far '
    Add-Result 'interest' "a far pile and a far felled tree are not sent to $label" ([bool]("$far" -match 'ok=True')) "$far"
    $there = Get-Line $name '^\[mp\] interest: there '
    Add-Result 'interest' "going there, $label gets the area with the pile and the felled tree, correct" ([bool]("$there" -match 'ok=True')) "$there"
    $back = Get-Line $name '^\[mp\] interest: home '
    Add-Result 'interest' "back home, $label forgets the far piles (felled trees stay felled)" ([bool]("$back" -match 'ok=True' -and "$back" -match 'felledKept=True')) "$back"
    $away = Get-Line $name '^\[mp\] interest: away '
    Add-Result 'interest' "changes far away are not sent to $label" ([bool]("$away" -match 'not sent=True')) "$away"
    $again = Get-Line $name '^\[mp\] interest: again '
    Add-Result 'interest' "coming back refreshes the area: taken pile gone, new pile there, tree standing again" ([bool]("$again" -match 'ok=True')) "$again"
    $sv = @(Read-Log $authority | Where-Object { $_ -match "^\[server\] interest '$label' #\d+: \+\d+ -\d+ regions" })
    Add-Result 'interest' "the server sends $label's area changes (InterestEvent)" ($sv.Count -ge 3) "$($sv.Count) area changes; last: $($sv | Select-Object -Last 1)"
}

# Far simulation of machines (0.30, stage 28, Main.MpFarSim, GameAuthority.FarSim.cs): the dedicated server places a furnace
# ~2.5 km from Anna (outside her interest area, far from every player): it keeps working coarsely and its progress is not sent;
# when she jumps there the region arrives with the furnace up to date, the server runs it fully again and bricks arrive live.
# 0.37 camera points (Main.MpCameraView37, agent N): units around the guest's free camera (185 m from the hero) are
# synced five times a second; a forged camera point far from everything own is pulled back and shows nothing.
function Test-CamView([string]$name, [string]$label) {
    $see = Get-Line $name '^\[mp\] camview-see: '
    $spy = Get-Line $name '^\[mp\] camview-spy: '
    Add-Result 'camview' "$label moves the free camera 185 m from her hero and gets the workers there about five times a second" ([bool]("$see" -match 'ok=True')) "$see"
    Add-Result 'camview' "a forged far camera point of $label is pulled back by the server and shows no units there" ([bool]("$spy" -match 'ok=True')) "$spy"
}

# 0.47 "Vogelschau" (Main.MpWideCamera47, package A): with the research Anna's free camera flies over her clan's far land
# (670 m from her hero), the server takes the camera point there and sends her workers' positions; a foreign clan's land
# is refused (client border, forged point clamped, its workers not in her interest); H brings the camera back.
function Test-WideCam([string]$name, [string]$label) {
    foreach ($k in @('limit', 'fly', 'load', 'foreign', 'back')) {
        $l = Get-Line $name "^\[mp\] widecam-$($k): "
        Add-Result 'widecam' "$label free camera with Vogelschau: $k" ([bool]("$l" -match 'ok=True')) "$l"
    }
    $err = Get-Line $name '^\[mp\] widecam-error: '
    if ($err) { Add-Result 'widecam' "$label free camera with Vogelschau runs without an exception" $false "$err" }
}

function Test-FarSim([string]$name, [string]$label) {
    $placed = Get-Line $name '^\[mp\] farsim: placed '
    Add-Result 'farsim' "the server places a far furnace that runs coarsely (S2), $label knows the building" ([bool]("$placed" -match 'ok=True')) "$placed"
    $away = Get-Line $name '^\[mp\] farsim: away '
    Add-Result 'farsim' "far away the furnace keeps producing on the server, its progress is not sent to $label" ([bool]("$away" -match 'ok=True')) "$away"
    $there = Get-Line $name '^\[mp\] farsim: there '
    Add-Result 'farsim' "coming near, $label gets the furnace up to date (units as the time allows) and the server runs it fully" ([bool]("$there" -match 'ok=True')) "$there"
    $live = Get-Line $name '^\[mp\] farsim: live '
    Add-Result 'farsim' "near it, further bricks reach $label live" ([bool]("$live" -match 'ok=True')) "$live"
    $done = Get-Line $name '^\[mp\] farsim: done '
    Add-Result 'farsim' "the test furnace is removed, $label is back home" ([bool]("$done" -match 'removed=True')) "$done"
}

# Worker intelligence (0.17, Main.MpIntelligence): the server refuses a rule at level 2; the client's team gets "Arbeiter:
# Programmierbar" (level 4, seen in her mirror) and her priority rule holds; a harmless rule stays and the hero goes back to
# level 1 (team level 2). The authority logs the same rules state; the dedicated server saves the rules in village.json.
function Test-Intelligence([string]$name, [string]$label, [string]$authority, [string]$authorityLabel, $World) {
    $r = Get-Line $name '^\[mp\] intelligence: '
    Add-Result 'intelligence' "$label reaches worker level 4 (Arbeiter: Programmierbar) and her rule holds (server checks the level)" ([bool]("$r" -match 'ok=True')) "$r"
    if ("$r" -match ' seen (team=\d+ level=4 rules=\S+ active=0 alarm=False porters=auto)') {
        $state = [regex]::Escape($Matches[1])
        $s = Get-Line $authority "^\[intel\] $state"
        Add-Result 'intelligence' "$authorityLabel has the same level, rules and active rules as $label" ([bool]$s) "$s"
    } else { Add-Result 'intelligence' "$authorityLabel has the same level, rules and active rules as $label" $false "no intelligence line: $r" }
    if ($World) {
        $file = Join-Path $World.FullName 'entities/village.json'
        Add-Result 'intelligence' 'server saves the worker rules with the village (entities/village.json)' ([bool]((Test-Path $file) -and ((Get-Content $file -Raw) -match '"amount":\s*99999'))) "$file"
    }
}

# Worker intelligence levels 0-2 (0.30, Main.MpWorkerLevels): in the level-2 test world "Arbeiter: Wiederholen" is refused (not
# needed); $label holds a new worker at "Befehle" (WorkerMindCommand), sees it held at level 0 and idle in her mirror
# and lets it go; makes it a carrier and sets the number of carriers (TransportCommand), seen in her mirror. The authority logs the same unit's mind changes and the world's start level 2.
function Test-WorkerLevels([string]$name, [string]$label, [string]$authority, [string]$authorityLabel) {
    $r = Get-Line $name '^\[mp\] workerlevels: '
    Add-Result 'workerlevels' "$label holds a worker at level 0 (Befehle) and lets it go; Wiederholen refused in a level-2 world" ([bool]("$r" -match 'ok=True')) "$r"
    if ("$r" -match 'unit #(\d+) held') {
        $id = $Matches[1]
        $h = Get-Line $authority "^\[intel\] unit #$id mind=1 \(Befehle\) level=0"
        Add-Result 'workerlevels' "$authorityLabel holds the same worker at level 0" ([bool]$h) "$h"
        $f = Get-Line $authority "^\[intel\] unit #$id mind=0 "
        Add-Result 'workerlevels' "$authorityLabel lets the worker use the village level again" ([bool]$f) "$f"
        $p = Get-Line $authority "^\[transport\] unit #$id carrier=True"
        Add-Result 'workerlevels' "$authorityLabel makes the same worker a carrier (role and number by command)" ([bool]$p) "$p"
    } else {
        Add-Result 'workerlevels' "$authorityLabel holds the same worker at level 0" $false "no unit in: $r"
        Add-Result 'workerlevels' "$authorityLabel lets the worker use the village level again" $false "no unit in: $r"
    }
    $st = Get-Line $authority '^\[intel\] world start level '
    Add-Result 'workerlevels' "$authorityLabel runs the test world at start level 2 (--mp-test)" ([bool]("$st" -match 'level 2$')) "$st"
}

# Script mods (0.18, Main.MpScripts / MpWatchScripts): $name asks the authority (debug command) to load the example mod
# "Morgenbrot" and to run its dawn hook. The authority runs the script (its log has the give/notify lines); $name runs no
# script herself (no authority, no "[scripts]" lines) and sees the notice and 5 more apples; a live observer sees the notice.
function Test-Scripts([string]$name, [string]$label, [string]$authority, [string]$authorityLabel, [string]$observer = '', [string]$observerLabel = '') {
    $r = Get-Line $name '^\[mp\] scripts: '
    Add-Result 'scripts' "$label sees the script's notice and +5 apples (server runs it, she does not)" ([bool]("$r" -match 'ok=True')) "$r"
    $give = Get-Line $authority '^\[scripts\] script_example/dawn\.lua give: item\.apple \+5'
    $note = Get-Line $authority '^\[scripts\] script_example/dawn\.lua notify: '
    Add-Result 'scripts' "$authorityLabel runs the script (give and notify through its API)" ([bool]$give -and [bool]$note) "$give | $note"
    $own = @(Read-Log $name | Where-Object { $_ -match '^\[scripts\] ' })
    Add-Result 'scripts' "$label loads and runs no scripts herself" ($own.Count -eq 0) ($own -join ' | ')
    if ($observer) {
        $o = Get-Line $observer '^\[mp\] scripts-seen: notice '
        Add-Result 'scripts' "$observerLabel sees the script's notice too" ([bool]$o) "$o"
    }
}

function Test-Errors([string]$group, [string[]]$names) {
    $bad = @()
    foreach ($n in $names) {
        $path = Join-Path $RunDir "$n.err"
        if (-not (Test-Path $path)) { continue }
        $lines = Get-Content -Encoding UTF8 $path | Where-Object { $_ -match '^(ERROR|SCRIPT ERROR|USER ERROR)' }
        # Known noise of headless runs: keyboard labels are not available without a display server.
        $lines = $lines | Where-Object { $_ -notmatch 'Not supported by this display server' }
        foreach ($l in $lines) { $bad += "${n}: $l" }
        $leak = Get-Content -Encoding UTF8 $path | Where-Object { $_ -match 'leaked|ObjectDB instances' }
        foreach ($l in $leak) { $bad += "${n}: $l" }
    }
    $detail = if ($bad.Count -eq 0) { 'none' } else { ($bad | Select-Object -Unique -First 6) -join ' | ' }
    $script:ReadNow = @{}; $script:ReadLast = @() # errors in a log are always told as they are
    Add-Result $group 'no errors in the logs' ($bad.Count -eq 0) $detail
}

# ---------------------------------------------------------------- scenario 1: dedicated server

$drinkA = $null; $drinkD = $null
$port = Get-FreeUdpPort
$idA = 'a0000000000000000000000000000001'
$idB = 'b0000000000000000000000000000002'
$idC = 'c0000000000000000000000000000003'
$setA = Write-Settings 'anna' 'Anna' $idA
$setB = Write-Settings 'ben' 'Ben' $idB
$setC = Write-Settings 'anna2' 'Anna' $idC
$setS = Write-Settings 'server' 'Server' 'f0000000000000000000000000000000'
$serverSaves = Join-Path $RunDir 'server_saves'
$stopFile = Join-Path $RunDir 'stop.txt'
$join = "127.0.0.1:$port"
$G = 'server'

$ready = $null
if ($script:RunServer) {
Start-Game 'server' @('--server', '--world=MpTest', '--seed=1', '--size=10000', "--port=$port", '--bind=127.0.0.1',
    "--saves=$serverSaves", "--settings=$setS", "--stop-file=$stopFile", '--quit-after=1800', '--log-time', '--debug-commands', '--village-sites-only') -Server | Out-Null
$ready = Wait-Line 'server' '^\[server\] ready' 60
Add-Result $G 'dedicated server starts on 127.0.0.1' ([bool]$ready -and [bool](Get-Line 'server' "listening on 127\.0\.0\.1:$port")) "$ready"
}

if ($ready) {
    # Anna stays until everybody who needs her has an answer: Ben (her walk, his leaving), the second "Anna" (her name is taken
    # only while she is there; slow to start he found the server empty and was let in) and Ben's rejoins.
    $annaHold = Join-Path $RunDir 'anna_may_leave.txt'
    Remove-Item -LiteralPath $annaHold -Force -ErrorAction SilentlyContinue
    Start-Game 'anna' (@("--join=$join", '--name=Anna', '--mp-test=a', '--mp-time=540', "--saves=$RunDir\anna_saves", "--settings=$setA") + $script:MpOnlyArg + "--mp-hold=$annaHold") | Out-Null
    $aJoined = Wait-Line 'anna' '^\[mp\] joined as' 300
    Start-Game 'ben' (@("--join=$join", '--name=Ben', '--mp-test=b', '--mp-time=70', "--saves=$RunDir\ben_saves", "--settings=$setB") + $script:MpOnlyArg) | Out-Null
    $bJoined = Wait-Line 'ben' '^\[mp\] joined as' 300
    Add-Result $G 'Anna connects' ([bool]$aJoined) "$aJoined"
    Add-Result $G 'Ben connects' ([bool]$bJoined) "$bJoined"

    if ($aJoined -and -not $script:Short) {
        Start-Game 'anna2' @("--join=$join", '--name=Anna', '--mp-test=reject', '--mp-time=10', "--saves=$RunDir\anna2_saves", "--settings=$setC") | Out-Null
        Wait-Exit 'anna2' 120 | Out-Null
        $rej = Get-Line 'anna2' '^\[mp\] join failed'
        Add-Result $G 'second "Anna" is rejected (name taken)' ([bool]$rej -and $rej -match 'vergeben' -and $script:Procs['anna2'].ExitCode -eq 0) "$rej (exit $($script:Procs['anna2'].ExitCode))"
    }

    # Data mods (stage 5): server and client load the same mods; a client with an extra mod is refused.
    if ($aJoined -and ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'mods')) { # 0.49: without the key its results were thrown away
        $srvMods = Get-Line 'server' '^\[mods\] \d+ active'
        $annaMods = Get-Line 'anna' '^\[mp\] mods:'
        $srvList = if ($srvMods -match 'active \((.*)\), \d+ disabled') { $Matches[1] } else { '?' }
        $annaList = if ($annaMods -match '^\[mp\] mods: (.*?) \|') { $Matches[1] } else { '!' }
        Add-Result 'mods' 'client and server report the same mods' ($srvList -eq $annaList -and $srvList -match 'example') "server: $srvList | Anna: $annaList"
        Add-Result 'mods' 'the spawn signpost comes with the snapshot' ([bool]("$annaMods" -match 'entity\.signpost')) "$annaMods"
        $extra = Join-Path $RunDir 'extra_mods\zz_extra'
        New-Item -ItemType Directory -Force (Join-Path $extra 'data') | Out-Null
        [IO.File]::WriteAllText((Join-Path $extra 'mod.json'), '{"id": "zz.extra", "name": "Extra-Mod", "version": "0.1"}')
        [IO.File]::WriteAllText((Join-Path $extra 'data\items.json'), '{"items": [{"id": "item.extra_test", "name": "Testding"}]}')
        $setM = Write-Settings 'mona' 'Mona' 'a0000000000000000000000000000007'
        Start-Game 'mona' @("--join=$join", '--name=Mona', '--mp-test=reject', '--mp-time=10', "--saves=$RunDir\mona_saves", "--settings=$setM", "--mods=$RunDir\extra_mods") | Out-Null
        Wait-Exit 'mona' 120 | Out-Null
        $mrej = Get-Line 'mona' '^\[mp\] join failed'
        Add-Result 'mods' 'a client with an extra mod is refused' ([bool]$mrej -and $mrej -match 'Mods passen nicht zum Server' -and $script:Procs['mona'].ExitCode -eq 0) "$mrej"
        # 0.18 (stage 44): the refusal names the exact mod and both versions.
        Add-Result 'mods' 'the refusal names the extra mod and its version' ([bool]("$mrej" -match 'Extra-Mod. \(zz\.extra\) 0\.1: der Server nutzt diese Mod nicht')) "$mrej"
        $oldEx = Join-Path $RunDir 'old_mods\example'
        New-Item -ItemType Directory -Force $oldEx | Out-Null
        [IO.File]::WriteAllText((Join-Path $oldEx 'mod.json'), '{"id": "example", "name": "Beispiel-Mod", "version": "0.9"}')
        $setO = Write-Settings 'otto' 'Otto' 'a0000000000000000000000000000008'
        Start-Game 'otto' @("--join=$join", '--name=Otto', '--mp-test=reject', '--mp-time=10', "--saves=$RunDir\otto_saves", "--settings=$setO", "--mods=$RunDir\old_mods") | Out-Null
        Wait-Exit 'otto' 120 | Out-Null
        $orej = Get-Line 'otto' '^\[mp\] join failed'
        Add-Result 'mods' 'another version of a server mod is refused with mod, needed and present version' ([bool]$orej -and $orej -match 'Beispiel-Mod. \(example\): Server braucht Version 1\.0, bei dir ist Version 0\.9 aktiv' -and $script:Procs['otto'].ExitCode -eq 0) "$orej"
        $srvOrder = Get-Line 'server' '^\[mods\] \d+ active'
        Add-Result 'mods' 'the server lists its active mods with versions' ([bool]("$srvOrder" -match 'example 1\.0 \[[0-9a-f]{12}\]')) "$srvOrder"
    }

    if ($bJoined) { Wait-Exit 'ben' 180 | Out-Null }
    if ($bJoined -and $script:RunRejoin) {
        Start-Game 'ben_rejoin' @("--join=$join", '--name=Ben', '--mp-test=rejoin', '--mp-time=8', "--saves=$RunDir\ben_saves", "--settings=$setB") | Out-Null
        Wait-Line 'ben_rejoin' '^\[mp\] joined as' 300 | Out-Null # 0.46: join limit as for every join (see ben_again)
        Wait-Exit 'ben_rejoin' 150 | Out-Null

        # Crash: Ben's game is killed (no goodbye) and he joins again before the server noticed. 0.49: his new game is started
        # first and waits right before connecting; started after the kill it could take longer than the server's timeout,
        # and then there was no stale connection left to replace.
        $benGo = Join-Path $RunDir 'ben_may_join.txt'
        Remove-Item -LiteralPath $benGo -Force -ErrorAction SilentlyContinue
        Start-Game 'ben_crash' @("--join=$join", '--name=Ben', '--mp-test=rejoin', '--mp-time=3600', "--saves=$RunDir\ben_saves", "--settings=$setB") | Out-Null
        $crashJoined = Wait-Line 'ben_crash' '^\[mp\] joined as' 300
        Start-Game 'ben_again' @("--join=$join", '--name=Ben', '--mp-test=rejoin', '--mp-time=6', "--saves=$RunDir\ben_saves", "--settings=$setB", "--mp-join-when=$benGo") | Out-Null
        Wait-Line 'ben_again' '^\[mp\] started after' 300 | Out-Null
        Stop-Process -Id $script:Procs['ben_crash'].Id -Force -ErrorAction SilentlyContinue
        [IO.File]::WriteAllText($benGo, 'go')
        # 0.46 fix (r46a/r46d): the join gets the same 300 s as every other join here (ben_crash, Anna, Ben). The old
        # Wait-Exit of 150 s covered join AND stay: in the busy first minutes of a full run a join took up to ~200 s
        # (ben_crash: 22:32:24 -> 22:35:42, server at 1-8 fps), so ben_again was stopped while loading the world.
        $againJoined = Wait-Line 'ben_again' '^\[mp\] joined as' 300
        Wait-Exit 'ben_again' 150 | Out-Null
        $replaced = Get-Line 'server' "^\[server\] 'Ben' #\d+ is replaced by a new connection"
        if (-not $replaced) { $replaced = 'not replaced; ' + (Get-Line 'server' "^\[server\] 'Ben' #\d+ left") }
        Add-Result $G 'rejoin after a crash replaces the stale connection' ([bool]$crashJoined -and $replaced -match 'is replaced by a new connection' -and [bool]$againJoined) "$replaced | $againJoined"
    }
    [IO.File]::WriteAllText($annaHold, 'go')
    if ($aJoined) { Wait-Exit 'anna' 1700 | Out-Null } # 0.32: more steps (generator, stock tabs, regrowth); 0.33: more again (server --quit-after 1800)
    # Carl joins after Anna left: her chest and its content must come with the snapshot.
    if ($aJoined) {
        $setK = Write-Settings 'carl' 'Carl' 'c0000000000000000000000000000006'
        Start-Game 'carl' @("--join=$join", '--name=Carl', '--mp-test=rejoin', '--mp-time=6', "--saves=$RunDir\carl_saves", "--settings=$setK") | Out-Null
        Wait-Line 'carl' '^\[mp\] joined as' 300 | Out-Null # 0.46: join limit as for every join (see ben_again)
        Wait-Exit 'carl' 150 | Out-Null
    }
}
[IO.File]::WriteAllText($stopFile, 'stop')
if ($script:RunServer) { Wait-Exit 'server' 60 | Out-Null }

if ($ready) {
    $script:SharedWorld = 'server'
    $players = Get-Line 'anna' '^\[mp\] players'
    $joins = @(Read-Log 'server' | Where-Object { $_ -match "^\[server\] '(.+)' #\d+ joined \(id \S+, colour (\d+)" } | ForEach-Object {
        if ($_ -match "^\[server\] '(.+)' #\d+ joined \(id \S+, colour (\d+)") { [pscustomobject]@{ Name = $Matches[1]; Colour = [int]$Matches[2] } } } | Select-Object -First 2)
    $uniqueNames = ($joins | Select-Object -ExpandProperty Name -Unique).Count -eq 2
    $uniqueColours = ($joins | Select-Object -ExpandProperty Colour -Unique).Count -eq 2
    Add-Result $G 'names and colours are unique' ($joins.Count -eq 2 -and $uniqueNames -and $uniqueColours -and $players -match 'Ben' -and $players -match 'Anna') "$players"

    Test-Seen $G 'anna' 'ben' 'Ben'
    Test-Seen $G 'ben' 'anna' 'Anna'
    Test-Seen $G 'anna' 'ben' 'Ben' 'figure'
    Test-Seen $G 'ben' 'anna' 'Anna' 'figure'

    $tp = Get-Line 'ben' '^\[mp\] teleport test'
    $tpOk = $false
    if ($tp -match 'corrected=True, back (\S+) m') { $tpOk = [double]::Parse($Matches[1], $Inv) -lt 3.0 }
    Add-Result $G 'implausible jump is corrected by the server' ($tpOk -and [bool](Get-Line 'server' 'implausible move')) "$tp"
    Test-Clock $G 'anna' 'Anna (client of the server)' 'server'
    Test-Clock $G 'ben' 'Ben (client of the server)' 'server'

    $left = Get-FirstLine 'anna' "^\[net\] 'Ben' #\d+ left"
    Add-Result $G 'leaving is announced to the others (quit)' ([bool]("$left" -match '\(quit\)')) "$left"

    $final = Get-Line 'ben' '^\[mp\] final self'
    $again = Get-Line 'ben_rejoin' '^\[mp\] joined as'
    $rejoinOk = $false; $detail = "before: $final | after: $again"
    if ($final -match 'x=(\S+) z=(\S+) inv=(.*)$') {
        $fx = [double]::Parse($Matches[1], $Inv); $fz = [double]::Parse($Matches[2], $Inv); $finv = $Matches[3]
        if ($again -match 'x=(\S+) z=(\S+) name=.* inv=(.*)$') {
            $ax = [double]::Parse($Matches[1], $Inv); $az = [double]::Parse($Matches[2], $Inv); $ainv = $Matches[3]
            $d = [Math]::Sqrt(($ax - $fx) * ($ax - $fx) + ($az - $fz) * ($az - $fz))
            $rejoinOk = ($d -lt 1.0) -and ($ainv -eq $finv)
            $detail = ("{0:0.00} m from where Ben left; inventory before '{1}' after '{2}'" -f $d, $finv, $ainv)
        }
    }
    $fromFile = Read-Log 'server' | Where-Object { $_ -match "^\[server\] 'Ben' .* from player file" }
    if ($script:RunRejoin) { Add-Result $G 'rejoin restores position and inventory' ($rejoinOk -and [bool]$fromFile) $detail }

    $fv = Get-Line 'ben' '^\[mp\] final vitals'
    $jv = Get-Line 'ben_rejoin' '^\[mp\] vitals at join'
    $vitalsOk = $false
    if ($fv -match 'food=(\S+) water=(\S+)') {
        $ff = [double]::Parse($Matches[1], $Inv); $fw = [double]::Parse($Matches[2], $Inv)
        if ($jv -match 'food=(\S+) water=(\S+)') {
            $jf = [double]::Parse($Matches[1], $Inv); $jw = [double]::Parse($Matches[2], $Inv)
            $vitalsOk = ([Math]::Abs($jf - $ff) -lt 1.5) -and ([Math]::Abs($jw - $fw) -lt 1.5) -and ($jf -lt 100 -or $jw -lt 100)
        }
    }
    Add-Result 'crafting+vitals' 'rejoin keeps food and water (not reset to full)' $vitalsOk "left: $fv | rejoined: $jv"

    $world = Get-ChildItem $serverSaves -Directory -Filter 'World_*' | Select-Object -First 1
    $filesOk = $false
    if ($world) { $filesOk = (Test-Path (Join-Path $world.FullName "players\$idA.json")) -and (Test-Path (Join-Path $world.FullName "players\$idB.json")) }
    $script:ReadNow = @{ anna = $true; ben = $true } # whose files these are
    Add-Result $G 'guest player files players/<PlayerId>.json written' $filesOk "$($world.FullName)\players"

    $stopped = Get-Line 'server' '^\[server\] saved world .*\(shutdown\)'
    Add-Result $G 'server stops cleanly on the stop file and saves' ([bool]$stopped -and $script:Procs['server'].ExitCode -eq 0) "$stopped"
    Test-Errors $G @('server', 'anna', 'ben', 'anna2', 'ben_rejoin', 'ben_again', 'carl')
    $drinkA = Test-CraftVitals 'crafting+vitals' 'anna' 'Anna (client of the server)'
    Test-BuildStations 'building' 'anna' 'Anna' 'carl' 'Carl (joining later)'
    # Levels (stage 11, Main.MpLevels)
    $lvlA = Get-Line 'anna' '^\[mp\] level:'
    Add-Result 'levels' 'Anna walks up stairs onto a platform (level +1)' ([bool]("$lvlA" -match 'up=True')) "$lvlA"
    $machA = Get-Line 'anna' '^\[mp\] machine:'
    Add-Result 'machines' 'Anna places a saw, puts wood in and takes planks out' ([bool]("$machA" -match 'ok=True')) "$machA"
    # Village (0.11): Anna deposits and builds; Carl (joining later) sees the stockpile she left.
    $finA = Test-Village 'anna' 'Anna' $null $null
    Test-Food 'anna' 'Anna' 'carl' 'Carl (joining later)' -GrainOnly
    Test-Construction 'anna' 'Anna' $null $null
    # Ben left long before and Carl joins after Anna: only the snapshot (the far site) can be seen; the live hero work is checked by Hanna.
    Test-Orders 'anna' 'Anna' @('carl') 'Carl (joining later)' -JoinedLater
    Test-Controls 'anna' 'Anna'
    Test-Mine 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater
    Test-Iron 'anna' 'Anna' # 0.34
    Test-Terrain35 'anna' 'Anna' @('ben', 'carl') 'carl' 'Carl (joining later)' # 0.35
    Test-Forestry 'anna' 'Anna' 'carl' 'Carl (joining later)'
    Test-BuildingUi 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater
    Test-FieldCare 'anna' 'Anna' $null $null
    Test-Animals 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater
    Test-Ramp 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater -World $world
    $carlV = Get-FirstLine 'carl' '^\[mp\] village= '
    $carlFin = if ("$carlV" -match 'village= (.*)$') { $Matches[1] } else { '!' }
    # 0.49: her workers go on after she left (they saw, mine, forge, eat), so Carl may get a later state than her last one.
    # The server logs every state (MainVillage.cs LogVillageStates): both must be exactly one of them, Carl's not an older one.
    $states = @(Read-Log 'server' | ForEach-Object { if ($_ -match '^\[village\] now (.*)$') { $Matches[1] } })
    $stateA = [array]::LastIndexOf($states, [string]$finA)
    $stateC = [array]::LastIndexOf($states, [string]$carlFin)
    Add-Result 'village' 'Carl (joining later) sees the stockpile Anna left' ($stateA -ge 0 -and $stateC -ge $stateA -and $finA -match 'item\.') "Anna (state $stateA of $($states.Count)): $finA | Carl (state $stateC): $carlFin"
    # Research and ages (0.12, Main.MpTech / MpWatchTech): Anna researches Tragekoerbe and advances to Dorf;
    # Carl (joining later) gets age, techs and the unlocked school with the snapshot; the server saves tech.json.
    # 0.49: the steps portals and ships on the same server raise the age on to Handwerk (portal and harbour need it).
    $techA = Get-Line 'anna' '^\[mp\] tech: '
    Add-Result 'research' 'Anna researches a tech and advances to Dorf through the research window; the school unlocks' ([bool]("$techA" -match 'ok=True')) "$techA"
    $techC = Get-FirstLine 'carl' '^\[mp\] tech= '
    Add-Result 'research' 'Carl (joining later) sees age Dorf, the researched tech and the unlocked school' ([bool]("$techC" -match 'age=age\.(village|craft) .*tech\.baskets.* school=open')) "$techC"
    $tfile = if ($world) { Join-Path $world.FullName 'entities/tech.json' } else { '' }
    Add-Result 'research' 'server saves the research state (entities/tech.json)' ([bool]($tfile -and (Test-Path $tfile) -and ((Get-Content $tfile -Raw) -match 'age\.(village|craft)'))) "$tfile"
    # 0.15 (Main.MpResearch): Anna pays Vorratsgruben with the wood in her inventory; the shown storage capacity rises;
    # Carl (joining later) gets the storage bonus with the snapshot.
    $res2A = Get-Line 'anna' '^\[mp\] research2: '
    Add-Result 'research' 'Anna pays a research with wood from her inventory; the shown storage capacity stays (0.36: it unlocks a store level)' ([bool]("$res2A" -match 'ok=True')) "$res2A"
    $techC2 = Get-FirstLine 'carl' '^\[mp\] tech= '
    Add-Result 'research' 'Carl (joining later) sees Vorratsgruben and the unlocked store level' ([bool]("$techC2" -match 'tech\.storage_pits.* storage=1')) "$techC2"
    # 0.31: research only in its own building: a school tech sent to the town centre is refused by the server.
    $resB = Get-Line 'anna' '^\[mp\] research-building: '
    Add-Result 'research' 'a school tech sent to the town centre is refused (German notice), the town centre window lists no school tech' ([bool]("$resB" -match 'ok=True')) "$resB"
    $srvResB = Get-Line 'server' '^\[tech\] #\d+ refused research tech\.\w+: .*nur im Geb'
    Add-Result 'research' 'the server logs the refused research at the wrong building' ([bool]$srvResB) "$srvResB"
    # Town centre (0.13): Anna takes stone out and drinks; Ben (connected meanwhile) or Carl (joining later) sees the stockpile.
    # Live observers only in scenario 2 (Hanna): Ben left before and Carl joins after Anna (the final stockpile is checked above).
    Test-TownCentre 'anna' 'Anna' $null $null
    Test-FoodStock 'anna' 'Anna' $null $null
    Test-StockTabs 'anna' 'Anna' $null $null # 0.32
    Test-TroopStrike 'anna' 'Anna' # 0.33
    Test-Combat36 'anna' 'Anna' # 0.36
    Test-Buildings34 'anna' 'Anna' # 0.34
    Test-Buildings36 'anna' 'Anna' # 0.36
    Test-Windows36 'anna' 'Anna' # 0.36
    # 0.49 (MainLook49.cs): a look changed in the running game reaches the server and the other guest's figure of her.
    $look = Get-Line 'anna' '^\[mp\] look49: '
    $lookCode = if ("$look" -match 'now wearing (\S+) ok=True') { $Matches[1] } else { 'none' }
    $lookSrv = Get-Line 'server' "^\[server\] 'Anna' #\d+ now wears "
    $lookBen = Get-Line 'ben' "^\[net\] 'Anna' now wears "
    Add-Result 'look49' 'Anna changes her look in the running game; the server passes it on' ("$lookSrv".EndsWith(" wears $lookCode")) "$look | $lookSrv"
    Add-Result 'look49' 'Ben sees Anna in the new look' ("$lookBen".EndsWith(" wears $lookCode, figure $lookCode")) "$lookBen"
    $ages44 = Get-Line 'anna' '^\[mp\] ages44: ' # 0.44 (TourAges44.cs)
    Add-Result 'ages44' 'Anna''s town centre window shows the threat line the server sent' ([bool]("$ages44" -match 'ok=True')) "$ages44"
    Test-Ui40 'anna' 'Anna' # 0.40
    Test-Ui42C 'anna' 'Anna' # 0.42
    Test-WorkerAi36 'anna' 'Anna' # 0.36
    Test-WarAcademy 'anna' 'Anna' # 0.37
    Test-Portals 'anna' 'Anna' # 0.37
    Test-Portals42 'anna' 'Anna' # 0.42
    Test-Sizes37 'anna' 'Anna' # 0.37
    Test-Sizes39 'anna' 'Anna' # 0.39
    Test-Piles40 'anna' 'Anna' # 0.40
    Test-Hut38 'anna' 'Anna' # 0.38
    Test-Smith38 'anna' 'Anna' # 0.38
    Test-Mine38 'anna' 'Anna' # 0.38
    Test-Entrances39 'anna' 'Anna' # 0.39
    Test-Doors 'anna' 'Anna'
    Test-HeroMove40 'anna' 'Anna' # 0.40
    Test-Weapons 'anna' 'Anna' # 0.34
    Test-Economy36 'anna' 'Anna' # 0.36
    Test-Materials39 'anna' 'Anna' # 0.39
    Test-WorkOrders 'anna' 'Anna'
    # Job board (0.12, Main.MpJobs): Anna raises "Bauen", idle workers build a storehouse site by themselves.
    $jA = Get-Line 'anna' '^\[mp\] jobs: '
    Add-Result 'jobs' 'Anna raises "Bauen": idle workers build a storehouse site by themselves, capacity +100' ([bool]("$jA" -match 'ok=True')) "$jA"
    # Job logic (0.15, Main.MpJobLogic): at a full wood store nobody goes chopping, the stock stays at the cap, idle workers build a site.
    $jlA = Get-Line 'anna' '^\[mp\] joblogic: '
    Add-Result 'joblogic' "Anna's full wood store: no gatherers, never over the cap; her idle workers build a storehouse site" ([bool]("$jlA" -match 'ok=True')) "$jlA"
    # Jumping (0.10, Main.MpJump / Main.WatchRemoteJumps): Ben jumps, Anna sees his figure go up and come down.
    $jumpB = Get-Line 'ben' '^\[mp\] jump:'
    Add-Result 'jump' 'Ben jumps and lands' ([bool]("$jumpB" -match 'ok=True')) "$jumpB"
    $seenJump = Get-Line 'anna' '^\[mp\] seen-jump .*name=Ben$'
    $seenOk = $false
    # 0.38: Anna's watcher reads the received states and the sender's Airborne flag (not her drawn figure once per frame,
    # whose peak depended on her frame rate: 0.57 of a 0.99 m jump under load). The peak she received must lie between
    # clearly up (0.3 m) and Ben's own highest point (the sender's rise), from at least two airborne states.
    $benRise = $null
    if ("$jumpB" -match 'rise=(\S+) ') { $benRise = [double]::Parse($Matches[1], $Inv) }
    if ($seenJump -match 'peak=(\S+) samples=(\d+) landed=True' -and $null -ne $benRise) {
        $pk = [double]::Parse($Matches[1], $Inv)
        $seenOk = $pk -ge 0.3 -and $pk -le $benRise + 0.05 -and [int]$Matches[2] -ge 2
    }
    Add-Result 'jump' "Anna sees Ben's figure jump up and come down" $seenOk "$seenJump (Ben's rise $benRise)"
    # Worker units (0.11, Main.MpWorkers / Main.MpWatchUnits): Anna spawns workers (debug command) and sends them to a tree;
    # Carl, joining after Anna left, gets them with the snapshot; the server saves them.
    $wA = Get-Line 'anna' '^\[mp\] workers:'
    Add-Result 'workers' 'Anna spawns workers and orders them to a tree: they walk, chop, carry and fell it' ([bool]("$wA" -match 'ok=True')) "$wA"
    if ("$wA" -match 'spawned=#(\d+)') {
        $uid = $Matches[1]
        $cseen = Get-Line 'carl' "^\[mp\] unit= #$uid "
        Add-Result 'workers' "Carl (joining later) gets Anna's workers with the snapshot" ([bool]$cseen) "$cseen"
    } else { Add-Result 'workers' "Carl (joining later) gets Anna's workers with the snapshot" $false 'no workers line' }
    # Tools (0.13, Main.MpTools / Main.MpWatchTools): Anna's worker breaks its stone axe and fetches a flint axe
    # from the stockpile, her own axe breaks; Carl (joining later) gets the worker's tool slots with the snapshot.
    $tA = Get-Line 'anna' '^\[mp\] tools: worker'
    Add-Result 'tools' "Anna's worker breaks its stone axe, fetches a flint axe from the stockpile and chops on" ([bool]("$tA" -match 'ok=True')) "$tA"
    $thA = Get-Line 'anna' '^\[mp\] tools: hero'
    Add-Result 'tools' "Anna's own axe wears out and breaks" ([bool]("$thA" -match 'ok=True')) "$thA"
    if ("$tA" -match 'worker #(\d+)') {
        $tuid = $Matches[1]
        $ct = Get-Line 'carl' "^\[mp\] unit-tools= #$tuid tool0=item\.flint_axe "
        # The defence step's wolf pack may kill this worker before Carl joins: then he must not get it at all.
        $died = Get-Line 'anna' "^\[death\] worker #$tuid "
        if ($died) {
            $any = Get-Line 'carl' "^\[mp\] unit-tools= #$tuid "
            Add-Result 'tools' "Carl (joining later) does not get the worker that fell later (defence step)" (-not $any) "$died | $any"
        } else {
            Add-Result 'tools' "Carl (joining later) gets the worker's flint axe with the snapshot" ([bool]$ct) "$ct"
        }
    } else { Add-Result 'tools' "Carl (joining later) gets the worker's flint axe with the snapshot" $false 'no tools line' }
    Test-Toolmaking 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater
    Test-Combat 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater
    Test-Defense 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater
    Test-Walls 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater # 0.31
    Test-Ways 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater # 0.37
    Test-Wall40 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater # 0.40
    Test-Sync36 'anna' 'Anna' # 0.36
    Test-Upgrades 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater
    Test-BuildingWindows 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater
    Test-Industry 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater
    Test-Caves 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater -World $world
    Test-CaveFight40 'anna' 'Anna' # 0.40
    Test-Caves38 'anna' 'Anna' 'ben' 'Ben' # 0.38
    Test-Fisher40 'anna' 'Anna' @('ben', 'ben_rejoin', 'ben_crash', 'ben_again', 'carl') $world # 0.40
    Test-Smelt39 'anna' 'Anna' @('ben', 'ben_rejoin', 'ben_crash', 'ben_again') 'carl' $world # 0.39
    Test-Brickworks45 'anna' 'Anna' 'carl' # 0.45
    Test-Power46 'anna' 'Anna' 'carl' # 0.46
    Test-Factory46 'anna' 'Anna' 'carl' # 0.46
    Test-Economy40 'anna' 'Anna' @('ben', 'ben_rejoin', 'ben_crash', 'ben_again') 'carl' $world # 0.40
    Test-Factions 'anna' 'Anna' 'carl' 'Carl (joining later)' -JoinedLater -World $world -authority 'server'
    Test-Runes 'anna' 'Anna' 'server' 'the dedicated server' -World $world
    Test-HeroSkills 'anna' 'Anna' 'server' 'the dedicated server' -World $world
    Test-Ui34 'anna' 'Anna' # 0.34
    Test-WorldEvents 'anna' 'Anna' 'carl' 'Carl (joining later)' 'server' -JoinedLater -World $world # 0.17
    Test-Intelligence 'anna' 'Anna' 'server' 'the dedicated server' -World $world
    Test-WorkerLevels 'anna' 'Anna' 'server' 'the dedicated server' # 0.30
    Test-Scripts 'anna' 'Anna' 'server' 'the dedicated server' # 0.18
    Test-Seasons 'anna' 'Anna' 'carl' 'Carl (joining later)' 'server' -JoinedLater -World $world -rampPeer 'ben' # 0.19 (0.31: Ben sees the storm ramp live)
    Test-Interest 'anna' 'Anna' 'server' # 0.20
    Test-ResearchPerks 'anna' 'Anna' 'server' # 0.34
    Test-Playtest36H 'anna' 'Anna' 'server' # 0.36
    Test-FarSim 'anna' 'Anna' # 0.30 stage 28
    Test-CamView 'anna' 'Anna' # 0.37
    Test-WideCam 'anna' 'Anna' # 0.47
    $ufile = if ($world) { Join-Path $world.FullName 'entities/units.json' } else { '' }
    Add-Result 'workers' 'server saves the units (entities/units.json)' ([bool]($ufile -and (Test-Path $ufile) -and ((Get-Content $ufile -Raw) -match '"worker"'))) "$ufile"
    $bfile = if ($world) { Join-Path $world.FullName 'entities/buildings.json' } else { '' }
    $bjson = if ($bfile -and (Test-Path $bfile)) { Get-Content $bfile -Raw } else { '' }
    Add-Result 'building' 'server saves the buildings (entities/buildings.json)' ([bool]($bjson -match '"building\.')) "$bfile"

    # ---- needs rules (GameAuthority)
    $R = 'needs rules'
    $target = Get-FirstLine 'anna' '^\[mp\] gather target (\S+)'
    if ($target -match 'gather target (\S+)') {
        $id = [regex]::Escape($Matches[1])
        $aDep = Get-Line 'anna' "^\[mp\] node $id depleted=True"
        $bDep = Get-Line 'ben' "^\[mp\] node $id depleted=True"
        Add-Result $R 'tree felled by Anna is gone for Anna and Ben' ([bool]$aDep -and [bool]$bDep) "$target | Anna: $aDep | Ben: $bDep"
    } else { Add-Result $R 'tree felled by Anna is gone for Anna and Ben' $false 'Anna found no tree' }
    $pick = Get-Line 'ben' '^\[mp\] pickup target #(\d+)'
    if ($pick -match 'pickup target #(\d+)') {
        $pileId = $Matches[1]
        $all = @(Get-Line 'anna' "^\[mp\] pile\+ #$pileId "), @(Get-Line 'ben' "^\[mp\] pile\+ #$pileId "), @(Get-Line 'anna' "^\[mp\] pile- #$pileId$"), @(Get-Line 'ben' "^\[mp\] pile- #$pileId$")
        $ok = ($all | Where-Object { $_ }).Count -eq 4
        Add-Result $R 'pile dropped by Anna appears and disappears for both' $ok ("pile #$pileId; " + (Get-Line 'ben' '^\[mp\] pickup done'))
    } else { Add-Result $R 'pile dropped by Anna appears and disappears for both' $false ((Get-Line 'anna' '^\[mp\] drop') + ' | ' + (Get-Line 'ben' '^\[mp\] pickup')) }
}

$script:SharedWorld = ''

# ---------------------------------------------------------------- 0.18 asset packs (stage 45)

# A second dedicated server with the example asset pack (tools/testmods_assets/asset_example). A client with the same pack
# joins; a client whose pack has another version (same mod version and data, so only the asset check differs) is
# refused with a German message that names the pack and both versions.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'assets') {
    $packSrc = Join-Path $Project 'tools\testmods_assets\asset_example'
    $packDirs = @{}
    foreach ($n in @('server', 'ok', 'bad')) {
        $d = Join-Path $RunDir "asset_mods_$n"
        New-Item -ItemType Directory -Force $d | Out-Null
        Copy-Item -Recurse -Force $packSrc (Join-Path $d 'asset_example')
        $packDirs[$n] = $d
    }
    $badManifest = Join-Path $packDirs['bad'] 'asset_example\mod.json'
    $badText = [IO.File]::ReadAllText($badManifest) -replace '("assets"\s*:\s*\{\s*"version"\s*:\s*)"1\.0"', '$1"1.1"'
    [IO.File]::WriteAllText($badManifest, $badText)
    $aport = Get-FreeUdpPort
    $ajoin = "127.0.0.1:$aport"
    $setAS = Write-Settings 'asrv' 'Server' 'f0000000000000000000000000000045'
    $setAO = Write-Settings 'aok' 'Olga' 'a0000000000000000000000000000045'
    $setAB = Write-Settings 'abad' 'Bert' 'b0000000000000000000000000000045'
    $aStop = Join-Path $RunDir 'asset_stop.txt'
    Start-Game 'asrv' @('--server', '--world=AssetTest', '--seed=45', '--size=4000', "--port=$aport", '--bind=127.0.0.1',
        "--saves=$RunDir\asrv_saves", "--settings=$setAS", "--stop-file=$aStop", '--quit-after=400', "--mods=$($packDirs['server'])") -Server | Out-Null
    $aReady = Wait-Line 'asrv' '^\[server\] ready' 90
    Add-Result 'assets' 'server with the example asset pack starts' ([bool]$aReady -and (Get-Line 'asrv' '^\[mods\] assets:') -match 'asset_example 1\.0') "$aReady | $(Get-Line 'asrv' '^\[mods\] assets:')"
    if ($aReady) {
        Start-Game 'abad' @("--join=$ajoin", '--name=Bert', '--mp-test=reject', '--mp-time=10', "--saves=$RunDir\abad_saves", "--settings=$setAB", "--mods=$($packDirs['bad'])") | Out-Null
        Start-Game 'aok' @("--join=$ajoin", '--name=Olga', '--mp-test=walk', '--mp-time=8', '--mp-only=assets', "--saves=$RunDir\aok_saves", "--settings=$setAO", "--mods=$($packDirs['ok'])") | Out-Null
        Wait-Exit 'abad' 150 | Out-Null
        Wait-Exit 'aok' 150 | Out-Null
        $srvPack = if ((Get-Line 'asrv' '^\[mods\] assets:') -match '\((.*)\)$') { $Matches[1] } else { '?' }
        $okPack = if ((Get-Line 'aok' '^\[mods\] assets:') -match '\((.*)\)$') { $Matches[1] } else { '!' }
        $okJoined = Get-Line 'aok' '^\[mp\] joined as'
        Add-Result 'assets' 'a client with the same asset pack (version and hash) joins' ([bool]$okJoined -and $srvPack -eq $okPack -and $srvPack -match '^asset_example 1\.0 \[[0-9a-f]{12}\]$') "server: $srvPack | Olga: $okPack | $okJoined"
        $arej = Get-Line 'abad' '^\[mp\] join failed'
        $badPack = Get-Line 'abad' '^\[mods\] assets:'
        Add-Result 'assets' 'a client with another asset pack version is refused (pack, server and client version named)' ([bool]$arej -and $arej -match 'Asset-Pakete passen nicht zum Server' -and $arej -match 'Asset-Beispiel' -and $arej -match 'Server Version 1\.0' -and $arej -match 'du Version 1\.1' -and $script:Procs['abad'].ExitCode -eq 0) "$arej | $badPack"
    }
    [IO.File]::WriteAllText($aStop, 'stop')
    Wait-Exit 'asrv' 90 | Out-Null
    Test-Errors 'assets' @('asrv', 'aok', 'abad')
}

# ---------------------------------------------------------------- 0.19 admin tools and backups (stage 48)

# A third dedicated server with a server.json (Alma is admin, message of the day, a backup every 6 s keeping 2,
# pause when empty, a status line every 3 s) and console commands on stdin. Udo (no rights) tries /kick and /save
# and is refused in German; Alma saves, kicks Udo (he sees the German reason), Udo rejoins, Alma bans him, his next
# join is refused; Alma makes a backup by hand; the server's automatic backups rotate.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'admin') {
    $dport = Get-FreeUdpPort
    $djoin = "127.0.0.1:$dport"
    $idAlma = 'a0000000000000000000000000000048'
    $idUdo = 'b0000000000000000000000000000048'
    $setDS = Write-Settings 'adsrv' 'Server' 'f0000000000000000000000000000048'
    $setDA = Write-Settings 'adm' 'Alma' $idAlma
    $setDU = Write-Settings 'usr' 'Udo' $idUdo
    $cfgDir = Join-Path $RunDir ('adsrv config ' + [char]0x00E4) # a space and an umlaut in the path (no literal: Windows PowerShell reads this file as ANSI)
    New-Item -ItemType Directory -Force $cfgDir | Out-Null
    $cfgPath = Join-Path $cfgDir 'server.json'
    $motd = 'Willkommen auf dem Testserver!'
    [IO.File]::WriteAllText($cfgPath, '{ "name": "Admin-Test", "admins": ["' + $idAlma + '"], "motd": "' + $motd + '", "backupMinutes": 0.1, "backupsKept": 2, ' +
        '"pauseWhenEmpty": true, "statusLogSeconds": 3 }', (New-Object Text.UTF8Encoding($false)))
    $stdin = Join-Path $RunDir 'adsrv.stdin.txt'
    [IO.File]::WriteAllText($stdin, "/say Hallo von der Konsole`nplayers`nstatus`n")
    $dStop = Join-Path $RunDir 'admin_stop.txt'
    $dSaves = Join-Path $RunDir 'adsrv_saves'
    $srvArgs = @('--headless', '--path', $Project, '--', '--server', '--world=AdminTest', '--seed=48', '--size=4000', "--port=$dport", '--bind=127.0.0.1',
        "--saves=$dSaves", "--settings=$setDS", "--config=$cfgPath", "--stop-file=$dStop", '--quit-after=7200')
    Remove-Item -LiteralPath $dStop -Force -ErrorAction SilentlyContinue
    $p = Start-Process -FilePath $Godot -ArgumentList (($srvArgs | ForEach-Object { Quote $_ }) -join ' ') -RedirectStandardInput $stdin `
        -RedirectStandardOutput (Join-Path $RunDir 'adsrv.out') -RedirectStandardError (Join-Path $RunDir 'adsrv.err') -PassThru -NoNewWindow
    $null = $p.Handle
    $script:Procs['adsrv'] = $p
    Write-Host ("{0:HH:mm:ss} started adsrv (pid {1}, stdin {2})" -f (Get-Date), $p.Id, $stdin)
    $dReady = Wait-Line 'adsrv' '^\[server\] ready' 90
    $cfgLine = Get-Line 'adsrv' '^\[server\] config '
    Add-Result 'admin' 'server reads server.json (path with space and umlaut): admins, backups, pause when empty' ([bool]$dReady -and "$cfgLine" -match '1 admins, backups every 0\.1 min \(keep 2\), pause when empty True') "$cfgLine"
    if ($dReady) {
        # Empty server: two paused status lines (as long as it takes, a loaded machine writes them later).
        $end = (Get-Date).AddSeconds(90)
        while ((Get-Date) -lt $end -and @(Read-Log 'adsrv' | Where-Object { $_ -match '^\[server\] status: players=0 .*paused=True' }).Count -lt 2) { Start-Sleep -Milliseconds 500 }
        Start-Game 'adm' @("--join=$djoin", '--name=Alma', '--mp-test=admin', '--mp-time=300', '--mp-only=admin', "--saves=$RunDir\adm_saves", "--settings=$setDA") | Out-Null
        Start-Game 'usr' @("--join=$djoin", '--name=Udo', '--mp-test=user', '--mp-time=150', '--mp-only=admin', "--saves=$RunDir\usr_saves", "--settings=$setDU") | Out-Null
        Wait-Exit 'usr' 200 | Out-Null
        Start-Game 'usr2' @("--join=$djoin", '--name=Udo', '--mp-test=user', '--mp-time=150', '--mp-only=admin', "--saves=$RunDir\usr_saves", "--settings=$setDU") | Out-Null
        Wait-Exit 'usr2' 200 | Out-Null
        Start-Game 'usr3' @("--join=$djoin", '--name=Udo', '--mp-test=reject', '--mp-time=10', "--saves=$RunDir\usr_saves", "--settings=$setDU") | Out-Null
        Wait-Exit 'usr3' 120 | Out-Null
        Wait-Exit 'adm' 300 | Out-Null
    }
    [IO.File]::WriteAllText($dStop, 'stop')
    Wait-Exit 'adsrv' 90 | Out-Null

    $say = Get-Line 'adsrv' '^\[chat\] Server: Hallo von der Konsole'
    $cin = Get-Line 'adsrv' '^\[console\] > /say Hallo von der Konsole'
    $cstatus = Get-Line 'adsrv' '^\[console\] players=0'
    Add-Result 'admin' 'the server reads console commands from stdin (/say, status)' ([bool]$say -and [bool]$cin -and [bool]$cstatus) "$cin | $say | $cstatus"
    $pausedLines = @(Read-Log 'adsrv' | Where-Object { $_ -match '^\[server\] status: players=0 .*paused=True .*h=(\S+)' } | ForEach-Object { if ($_ -match ' h=(\S+)') { $Matches[1] } })
    $pauseOn = Get-FirstLine 'adsrv' '^\[server\] no players connected: simulation paused'
    $pauseOff = Get-FirstLine 'adsrv' '^\[server\] a player joined: simulation runs again'
    $frozen = $pausedLines.Count -ge 2 -and $pausedLines[0] -eq $pausedLines[1]
    Add-Result 'admin' 'an empty server pauses (pauseWhenEmpty), the clock stands still, a join resumes it' ([bool]$pauseOn -and [bool]$pauseOff -and $frozen) "paused status lines $($pausedLines.Count) h=[$($pausedLines -join ', ')] | $pauseOn | $pauseOff"
    $motdSeen = Get-Line 'usr' "^\[mp\] chat: Motd Server: $([regex]::Escape($motd))"
    Add-Result 'admin' 'a joining player gets the message of the day' ([bool]$motdSeen) "$motdSeen"
    $ref = Get-Line 'usr' '^\[mp\] admin-refused: '
    $srvRef = Get-Line 'adsrv' "^\[admin\] refused '/kick Alma' from Udo"
    Add-Result 'admin' 'a non-admin is refused with a German message (/kick, /save), checked on the server' ([bool]("$ref" -match 'ok=True') -and [bool]$srvRef) "$ref | $srvRef"
    $uCmd = Get-Line 'usr' '^\[mp\] admin-commands: user '
    $aCmd = Get-Line 'adm' '^\[mp\] admin-commands: admin '
    Add-Result 'admin' '0.31: a player without rights neither sees nor completes /kick (/help, Tab); the admin does; the completion lists differ' ([bool]("$uCmd" -match 'ok=True') -and [bool]("$aCmd" -match 'ok=True')) "$uCmd | $aCmd"
    $isAdmin = Get-Line 'adm' '^\[mp\] admin: Udo there True, I am admin True'
    $aSave = Get-Line 'adm' '^\[mp\] admin-save: '
    $srvSave = Get-Line 'adsrv' "^\[server\] saved world 'AdminTest' \(command\)"
    Add-Result 'admin' 'the admin (server.json) knows her role and saves with /save' ([bool]$isAdmin -and [bool]("$aSave" -match 'ok=True') -and [bool]$srvSave) "$isAdmin | $aSave | $srvSave"
    $aKick = Get-Line 'adm' '^\[mp\] admin-kick: '
    $uLost = Get-Line 'usr' '^\[net\] connection lost: '
    $srvLeft = Get-Line 'adsrv' "^\[server\] 'Udo' #\d+ left \(kicked\)"
    Add-Result 'admin' 'the admin kicks Udo; he sees the German reason' ([bool]("$aKick" -match 'ok=True') -and "$uLost" -match 'Du wurdest vom Server geworfen\. Grund: Testgrund' -and [bool]$srvLeft) "$aKick | $uLost | $srvLeft"
    # 0.34: the server's welcome proves the rejoin; under heavy load the ban may come before Udo's world has loaded.
    $u2Joined = Get-Line 'usr2' '^\[mp\] joined as|^\[net\] welcome: '
    $aBan = Get-Line 'adm' '^\[mp\] admin-ban: '
    $u2Lost = Get-Line 'usr2' '^\[net\] connection lost: '
    Add-Result 'admin' 'after a kick Udo may rejoin; the ban removes him with a German reason' ([bool]$u2Joined -and [bool]("$aBan" -match 'ok=True') -and "$u2Lost" -match 'Du wurdest auf diesem Server gesperrt\. Grund: Spam im Chat') "$u2Joined | $aBan | $u2Lost"
    $u3 = Get-Line 'usr3' '^\[mp\] join failed'
    $bansFile = Join-Path $cfgDir 'bans.json'
    $bansText = if (Test-Path $bansFile) { [IO.File]::ReadAllText($bansFile) } else { '' }
    Add-Result 'admin' 'a banned player cannot join again (German reason), the ban is stored in bans.json' ("$u3" -match 'Du bist auf diesem Server gesperrt\. Grund: Spam im Chat' -and $script:Procs['usr3'].ExitCode -eq 0 -and $bansText -match $idUdo) "$u3 | bans.json has Udo: $($bansText -match $idUdo)"
    $aBackup = Get-Line 'adm' '^\[mp\] admin-backup: '
    $autoLines = @(Read-Log 'adsrv' | Where-Object { $_ -match '^\[backup\] auto #\d+:' })
    $lastAuto = $autoLines | Select-Object -Last 1
    $bdir = Get-ChildItem -Path $dSaves -Directory | Where-Object { Test-Path (Join-Path $_.FullName 'backups') } | Select-Object -First 1
    $zips = if ($bdir) { @(Get-ChildItem -Path (Join-Path $bdir.FullName 'backups') -Filter '*.zip') } else { @() }
    $rotatingFiles = @($zips | Where-Object { $_.Name -match '_(auto|beenden)\.zip$' }).Count
    $manualFiles = @($zips | Where-Object { $_.Name -match '_manuell\.zip$' }).Count
    Add-Result 'admin' 'the server backs up every 6 s and keeps 2 (rotation incl. the shutdown backup); /backup adds a manual one' ($autoLines.Count -ge 3 -and "$lastAuto" -match 'rotating kept 2/2' -and $rotatingFiles -eq 2 -and $manualFiles -ge 1 -and "$aBackup" -match 'ok=True') "$($autoLines.Count) automatic backups, last: $lastAuto | files: $rotatingFiles rotating, $manualFiles manual | $aBackup"
    Test-Errors 'admin' @('adsrv', 'adm', 'usr', 'usr2', 'usr3')
}

# ---------------------------------------------------------------- 0.42 join with a password, data folder, mod fix

# A dedicated server keeping everything in its data folder (--data-dir, as the start scripts do: server.json, Welten,
# mods, logs) with a password. Pia types a wrong one, is asked again, types the right one and keeps it; then her
# guest checks run (line preview, typing, clan colour and banners). Pia again: the saved password, no question. Paul
# answers nothing and is refused after --password-seconds. Max has an extra mod: "Mods passend machen" switches it off
# and he joins.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'join42') {
    $pport = Get-FreeUdpPort
    $pjoin = "127.0.0.1:$pport"
    $pData = Join-Path $RunDir 'pw server\Server'
    New-Item -ItemType Directory -Force $pData | Out-Null
    [IO.File]::WriteAllText((Join-Path $pData 'server.json'), '{ "name": "Passwort-Test", "password": "geheim" }', (New-Object Text.UTF8Encoding($false)))
    [IO.File]::Copy((Write-Settings 'pwsrv_tmp' 'Server' 'f0000000000000000000000000000042'), (Join-Path $pData 'settings.json'), $true)
    $setPA = Write-Settings 'pwa' 'Pia' 'a0000000000000000000000000000042'
    $setPC = Write-Settings 'pwc' 'Paul' 'b0000000000000000000000000000042'
    $setPM = Write-Settings 'mfx' 'Max' 'c0000000000000000000000000000042'
    $pStop = Join-Path $RunDir 'pw_stop.txt'
    Start-Game 'pwsrv' @('--server', '--world=PassTest', '--seed=42', '--size=4000', "--port=$pport", '--bind=127.0.0.1', "--data-dir=$pData",
        "--stop-file=$pStop", '--quit-after=500', '--debug-commands', '--village-sites-only', '--password-seconds=6') -Server | Out-Null
    $pReady = Wait-Line 'pwsrv' '^\[server\] ready' 90
    $pFolder = Get-Line 'pwsrv' '^\[server\] data folder: '
    Add-Result 'join42' 'the server keeps server.json, worlds and logs in its data folder' ([bool]$pReady -and [bool]$pFolder -and (Test-Path (Join-Path $pData 'Welten')) -and (Test-Path (Join-Path $pData 'logs\server.log')) -and [bool](Get-Line 'pwsrv' ('^\[server\] config ' + [regex]::Escape($pData) + '.server\.json: name .Passwort-Test.'))) "$pFolder | Welten: $(Test-Path (Join-Path $pData 'Welten')) | log: $(Test-Path (Join-Path $pData 'logs\server.log'))"
    if ($pReady) {
        Start-Game 'pwa' @("--join=$pjoin", '--name=Pia', '--mp-test=pw', '--mp-time=240', "--saves=$RunDir\pwa_saves", "--settings=$setPA", '--password-answers=falsch,geheim', '--password-keep') | Out-Null
        Start-Game 'pwc' @("--join=$pjoin", '--name=Paul', '--mp-test=reject', '--mp-time=10', "--saves=$RunDir\pwc_saves", "--settings=$setPC") | Out-Null
        $extraM = Join-Path $RunDir 'mfx_mods\zz_extra'
        New-Item -ItemType Directory -Force (Join-Path $extraM 'data') | Out-Null
        [IO.File]::WriteAllText((Join-Path $extraM 'mod.json'), '{"id": "zz.extra", "name": "Extra-Mod", "version": "0.1"}')
        [IO.File]::WriteAllText((Join-Path $extraM 'data\items.json'), '{"items": [{"id": "item.extra_test", "name": "Testding"}]}')
        Start-Game 'mfx' @("--join=$pjoin", '--name=Max', '--mp-test=pwb', '--mp-time=60', "--saves=$RunDir\mfx_saves", "--settings=$setPM", '--password=geheim', '--mod-fix-auto', "--mods=$RunDir\mfx_mods") | Out-Null
        Wait-Exit 'pwc' 150 | Out-Null
        Wait-Exit 'mfx' 200 | Out-Null
        Wait-Exit 'pwa' 300 | Out-Null
        Start-Game 'pwb' @("--join=$pjoin", '--name=Pia', '--mp-test=pwb', '--mp-time=60', "--saves=$RunDir\pwa_saves", "--settings=$setPA") | Out-Null
        Wait-Exit 'pwb' 200 | Out-Null
    }
    [IO.File]::WriteAllText($pStop, 'stop')
    Wait-Exit 'pwsrv' 90 | Out-Null

    $asks = @(Read-Log 'pwa' | Where-Object { $_ -match '^\[join\] password asked: ' })
    $aJoin = Get-Line 'pwa' '^\[mp\] joined as'
    $aSaved = Get-Line 'pwa' '^\[join\] password saved for 127\.0\.0\.1:'
    $secPA = Join-Path $RunDir 'pwa.settings.secrets.json' # 0.43: kept passwords are encrypted beside the settings (ClientSecrets)
    $setText = if (Test-Path $secPA) { [IO.File]::ReadAllText($secPA) } else { '' }
    $srvAsk = @(Read-Log 'pwsrv' | Where-Object { $_ -match "'Pia': password (missing|wrong), asked" })
    Add-Result 'join42' 'the server asks for the password, a wrong one is asked again, the right one joins and is saved' ($asks.Count -eq 2 -and "$($asks[0])" -match 'wrong=False' -and "$($asks[1])" -match 'wrong=True' -and [bool]$aJoin -and [bool]$aSaved -and $setText -match "127\.0\.0\.1:$pport" -and $setText -notmatch 'geheim' -and $srvAsk.Count -eq 2) "asks: $($asks -join ' / ') | $aJoin | $aSaved | secrets have it (encrypted): $($setText -match "127\.0\.0\.1:$pport") $($setText -notmatch 'geheim') | server: $($srvAsk -join ' / ')"
    $bUse = Get-Line 'pwb' '^\[join\] using the saved password'
    $bAsk = Get-Line 'pwb' '^\[join\] password asked'
    $bJoin = Get-Line 'pwb' '^\[mp\] joined as'
    Add-Result 'join42' 'a saved password joins without a question' ([bool]$bUse -and -not $bAsk -and [bool]$bJoin) "$bUse | asked: $bAsk | $bJoin"
    $cFail = Get-Line 'pwc' '^\[mp\] join failed'
    $cSrv = Get-Line 'pwsrv' '^\[server\] #\d+: no password within 6 s, refused'
    Add-Result 'join42' 'without an answer the server refuses after the waiting time (German text)' ("$cFail" -match 'Zeit f.r das Passwort abgelaufen' -and [bool]$cSrv -and $script:Procs['pwc'].ExitCode -eq 0) "$cFail | $cSrv"
    $mOffer = Get-Line 'mfx' '^\[join\] mod fix offered: '
    $mApplied = Get-Line 'mfx' '^\[join\] mod fix applied: '
    $mJoin = Get-Line 'mfx' '^\[mp\] joined as'
    Add-Result 'join42' 'an extra mod is switched off by "Mods passend machen" and the join succeeds (password kept)' ("$mOffer" -match 'Extra-Mod. ausschalten' -and [bool]$mApplied -and [bool]$mJoin -and -not (Get-Line 'mfx' '^\[join\] password asked')) "$mOffer | $mApplied | $mJoin"
    foreach ($check in @('guest line preview', 'typing in the clan name', 'clan founded with colour', 'colour changed to')) {
        $line = Get-Line 'pwa' ('^\[mp\] join42: ' + $check)
        Add-Result 'join42' "0.42 guest: $check" ([bool]("$line" -match 'ok=True')) "$line"
    }
    Test-Errors 'join42' @('pwsrv', 'pwa', 'pwb', 'pwc', 'mfx')
}

# ---------------------------------------------------------------- 0.43 server hardening

# A dedicated server with --guard-loopback (local connections are limited per address too). Gerd floods the chat with
# 30 lines: a few arrive, the rest is dropped with a warning, he stays and a normal line passes later. His raw test
# connections: a 100 KB packet before the login closes the connection; of four that never log in the fourth is closed.
# Then a flood of 200 lines kicks him (German reason).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'guard43') {
    $gport = Get-FreeUdpPort
    $gjoin = "127.0.0.1:$gport"
    $gStop = Join-Path $RunDir 'guard_stop.txt'
    $setG = Write-Settings 'grd' 'Gerd' 'a0000000000000000000000000000043'
    Start-Game 'grdsrv' @('--server', '--world=GuardTest', '--seed=43', '--size=4000', "--port=$gport", '--bind=127.0.0.1', "--saves=$RunDir\grd_server_saves",
        "--settings=$(Write-Settings 'grdsrv' 'Server' 'f0000000000000000000000000000043')", "--stop-file=$gStop", '--quit-after=600', '--debug-commands', '--village-sites-only', '--guard-loopback') -Server | Out-Null
    $gReady = Wait-Line 'grdsrv' '^\[server\] ready' 90
    if ($gReady) {
        Start-Game 'grd' @("--join=$gjoin", '--name=Gerd', '--mp-test=guard', '--mp-time=150', "--saves=$RunDir\grd_saves", "--settings=$setG") | Out-Null
        Wait-Exit 'grd' 400 | Out-Null
    }
    [IO.File]::WriteAllText($gStop, 'stop')
    Wait-Exit 'grdsrv' 90 | Out-Null
    Add-Result 'guard43' 'the guard server starts' ([bool]$gReady) "$gReady"
    foreach ($check in @('chat flood throttled', 'a normal line passes later', 'a 100 KB packet before the login closes the connection', 'four connections without login', 'a lasting flood kicks')) {
        $line = Get-Line 'grd' ('^\[mp\] guard43: ' + [regex]::Escape($check))
        Add-Result 'guard43' "0.43 guard: $check" ([bool]("$line" -match 'ok=True')) "$line"
    }
    $sBig = Get-Line 'grdsrv' '^\[guard\] #\d+ from \S+: packet of \d+ bytes before the login'
    $sPend = Get-Line 'grdsrv' '^\[guard\] #\d+ from \S+: 3 connections of this address are still logging in, closed'
    $sKick = Get-Line 'grdsrv' "^\[server\] 'Gerd' #\d+ left \(kicked\)"
    $gLost = Get-Line 'grd' '^\[net\] connection lost: '
    Add-Result 'guard43' 'the server logs the closed connections and the kick; Gerd sees the German reason' ([bool]$sBig -and [bool]$sPend -and [bool]$sKick -and "$gLost" -match 'Spam') "$sBig | $sPend | $sKick | $gLost"
    Test-Errors 'guard43' @('grdsrv', 'grd')
}

# ---------------------------------------------------------------- 0.43 player identity

# The public PlayerId is not enough to log in (PlayerIdentities, ClientSecrets): Vera (admin in server.json) joins and
# leaves. Tom names her public id in his settings, but has his own secret key: he gets an own identity (new spawn, so not
# her player file and inventory; no admin). Vera with her key is Vera again (her player file, admin).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'ident43') {
    $iport = Get-FreeUdpPort
    $ijoin = "127.0.0.1:$iport"
    $idVera = 'a0000000000000000000000000000143'
    $iData = Join-Path $RunDir 'ident server'
    New-Item -ItemType Directory -Force $iData | Out-Null
    [IO.File]::WriteAllText((Join-Path $iData 'server.json'), '{ "name": "Identitaet", "admins": ["' + $idVera + '"] }', (New-Object Text.UTF8Encoding($false)))
    [IO.File]::Copy((Write-Settings 'idsrv_tmp' 'Server' 'f0000000000000000000000000000143'), (Join-Path $iData 'settings.json'), $true)
    $setIV = Write-Settings 'idv' 'Vera' $idVera
    $setIT = Write-Settings 'idt' 'Tom' $idVera # her public id, his own key (idt.settings.secrets.json)
    $iStop = Join-Path $RunDir 'ident_stop.txt'
    Start-Game 'idsrv' @('--server', '--world=IdentTest', '--seed=43', '--size=4000', "--port=$iport", '--bind=127.0.0.1', "--data-dir=$iData",
        "--stop-file=$iStop", '--quit-after=400', '--village-sites-only') -Server | Out-Null
    $iReady = Wait-Line 'idsrv' '^\[server\] ready' 90
    if ($iReady) {
        Start-Game 'idv' @("--join=$ijoin", '--name=Vera', '--mp-test=walk', '--mp-time=8', '--mp-only=ident43', "--saves=$RunDir\idv_saves", "--settings=$setIV") | Out-Null
        Wait-Exit 'idv' 150 | Out-Null
        Start-Game 'idt' @("--join=$ijoin", '--name=Tom', '--mp-test=walk', '--mp-time=6', '--mp-only=ident43', "--saves=$RunDir\idt_saves", "--settings=$setIT") | Out-Null
        Wait-Exit 'idt' 150 | Out-Null
        Start-Game 'idv2' @("--join=$ijoin", '--name=Vera', '--mp-test=rejoin', '--mp-time=6', "--saves=$RunDir\idv_saves", "--settings=$setIV") | Out-Null
        Wait-Exit 'idv2' 150 | Out-Null
    }
    [IO.File]::WriteAllText($iStop, 'stop')
    Wait-Exit 'idsrv' 90 | Out-Null

    $vFirst = Get-FirstLine 'idsrv' "^\[server\] 'Vera' #\d+ joined \(id $idVera, .*identity new, admin True\)"
    Add-Result 'ident43' 'a new player id is bound to the key of its first join (admin from server.json)' ([bool]$vFirst) "$vFirst"
    $tOwn = Get-Line 'idsrv' "^\[server\] #\d+ 'Tom': player id $idVera belongs to another key . own identity (\w+)"
    $tId = if ("$tOwn" -match 'own identity (\w+)') { $Matches[1] } else { '' }
    $tJoin = Get-Line 'idsrv' "^\[server\] 'Tom' #\d+ joined \(id (\w+), .*identity own, admin False\) at .* from new spawn"
    $tClient = Get-Line 'idt' '^\[mp\] joined as '
    Add-Result 'ident43' "Vera's public id with another key: an own identity, new spawn (not her player file and inventory), no admin" ([bool]$tOwn -and $tId.Length -eq 32 -and $tId -ne $idVera -and "$tJoin" -match "id $tId," -and "$tClient" -match "id=$tId ") "$tOwn | $tJoin | $tClient"
    $vAgain = Get-Line 'idv2' '^\[mp\] joined as |^\[net\] welcome: '
    $vSrv = Get-Line 'idsrv' "^\[server\] 'Vera' #\d+ joined \(id $idVera, .*identity known, admin True\) at .* from player file"
    Add-Result 'ident43' 'Vera with her key is Vera again: her player file and admin rights' ([bool]$vAgain -and [bool]$vSrv) "$vAgain | $vSrv"
    $idFile = Join-Path $iData 'identities.json'
    $idText = if (Test-Path $idFile) { [IO.File]::ReadAllText($idFile) } else { '' }
    $secV = Join-Path $RunDir 'idv.settings.secrets.json'
    $secT = Join-Path $RunDir 'idt.settings.secrets.json'
    $secText = if (Test-Path $secV) { [IO.File]::ReadAllText($secV) } else { '' }
    Add-Result 'ident43' 'the server keeps only hashes (identities.json), the clients their keys encrypted (settings.secrets.json)' ($idText -match $idVera -and $idText -match '"hash"' -and $tId.Length -gt 0 -and $idText -match $tId -and (Test-Path $secT) -and $secText -match "127\.0\.0\.1:$iport" -and $secText -match 'dpapi:') "identities: $(Test-Path $idFile) | secrets: $(Test-Path $secV) $(Test-Path $secT)"
    Test-Errors 'ident43' @('idsrv', 'idv', 'idt', 'idv2')
}

# ---------------------------------------------------------------- 0.42 web administration

# A dedicated server with the web administration on a free TCP port (127.0.0.1 only). The server makes the admin token
# at its first start (server.json) and prints it once. The page loads; the API refuses without a session, refuses two
# wrong tokens, logs in with the right one (HttpOnly, SameSite=Strict cookie); the status lists the guest Wim; a POST
# without the CSRF token is refused; with it the panel says something in the chat, changes the greeting in server.json,
# kicks Wim (he sees the reason) and stops the server. webadmin.log has every step.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'admin_web') {
    $wport = Get-FreeUdpPort
    $wjoin = "127.0.0.1:$wport"
    $aport = 0
    while ($script:NextPort -gt 0 -and $aport -eq 0) {
        $try = $script:NextPort; $script:NextPort++
        try { $t = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback, $try); $t.Start(); $t.Stop(); $aport = $try } catch { }
    }
    if ($aport -eq 0) { $t = New-Object Net.Sockets.TcpListener ([Net.IPAddress]::Loopback, 0); $t.Start(); $aport = $t.LocalEndpoint.Port; $t.Stop() }
    $setWS = Write-Settings 'websrv' 'Server' 'f0000000000000000000000000000042'
    $setWW = Write-Settings 'webwim' 'Wim' 'c0000000000000000000000000000042'
    $wcfgDir = Join-Path $RunDir 'websrv_cfg'
    New-Item -ItemType Directory -Force $wcfgDir | Out-Null
    $wcfg = Join-Path $wcfgDir 'server.json'
    [IO.File]::WriteAllText($wcfg, '{ "name": "Web-Test", "statusLogSeconds": 0 }', (New-Object Text.UTF8Encoding($false)))
    Start-Game 'websrv' @('--server', '--world=WebTest', '--seed=42', '--size=4000', "--port=$wport", '--bind=127.0.0.1', "--admin-port=$aport",
        "--saves=$RunDir\websrv_saves", "--settings=$setWS", "--config=$wcfg", '--no-console', '--quit-after=400') -Server | Out-Null
    $wReady = Wait-Line 'websrv' "^\[webadmin\] listening on http://127\.0\.0\.1:$aport/ \(only this computer\)" 90
    $tokenLine = Get-Line 'websrv' '^\[webadmin\] Neuer Admin-Token'
    $wjson = if (Test-Path $wcfg) { [IO.File]::ReadAllText($wcfg) | ConvertFrom-Json } else { $null }
    $token = if ($wjson) { "$($wjson.webAdmin.token)" } else { '' }
    Add-Result 'admin_web' 'the panel listens on 127.0.0.1 only; the token is made at the first start, stored in server.json and printed once' ([bool]$wReady -and $token.Length -eq 32 -and "$tokenLine" -match $token) "$wReady | token in server.json: $($token.Length) chars | printed: $([bool]$tokenLine)"
    $base = "http://127.0.0.1:$aport"
    $script:WebCookie = $null; $script:WebCsrf = $null
    function Invoke-WebAdmin([string]$method, [string]$path, [string]$json = $null, [switch]$NoCsrf) {
        $h = @{}
        if ($script:WebCsrf -and -not $NoCsrf) { $h['X-CSRF-Token'] = $script:WebCsrf }
        $req = @{ Uri = $base + $path; Method = $method; Headers = $h; UseBasicParsing = $true; TimeoutSec = 30 }
        if ($script:WebCookie) {
            # Windows PowerShell ignores a Cookie header: the session cookie goes into a web session.
            $ws = New-Object Microsoft.PowerShell.Commands.WebRequestSession
            $ws.Cookies.Add((New-Object Net.Cookie('gw_admin', $script:WebCookie, '/', '127.0.0.1')))
            $req['WebSession'] = $ws
        }
        if ($json -ne $null -and $json -ne '') { $req['Body'] = [Text.Encoding]::UTF8.GetBytes($json); $req['ContentType'] = 'application/json' }
        try {
            $r = Invoke-WebRequest @req
            return [pscustomobject]@{ Status = [int]$r.StatusCode; Body = $r.Content; Headers = $r.Headers }
        } catch [Net.WebException] {
            $resp = $_.Exception.Response
            if (-not $resp) { return [pscustomobject]@{ Status = 0; Body = "$($_.Exception.Message)"; Headers = @{} } }
            return [pscustomobject]@{ Status = [int]$resp.StatusCode; Body = "$($_.ErrorDetails.Message)"; Headers = $resp.Headers }
        }
    }
    if ($wReady) {
        $page = Invoke-WebAdmin 'GET' '/'
        $csp = "$($page.Headers['Content-Security-Policy'])"
        Add-Result 'admin_web' 'the page loads (texts from app.js in German, no external files, Content-Security-Policy)' ($page.Status -eq 200 -and $page.Body -match 'data-t="page.heading"' -and "$((Invoke-WebAdmin 'GET' '/app.js').Body)" -match 'Server-Verwaltung' -and $page.Body -notmatch 'https?://' -and $csp -match "default-src 'none'") "status $($page.Status), csp '$csp'"
        $noSession = Invoke-WebAdmin 'GET' '/api/status'
        $bad1 = Invoke-WebAdmin 'POST' '/api/login' '{"secret":"falsch"}'
        $bad2 = Invoke-WebAdmin 'POST' '/api/login' '{"secret":"auch-falsch"}'
        Add-Result 'admin_web' 'without a session the API answers 401; wrong tokens are refused (German)' ($noSession.Status -eq 401 -and $bad1.Status -eq 401 -and $bad2.Status -eq 401 -and $bad1.Body -match 'Token oder Passwort falsch') "status $($noSession.Status), wrong logins $($bad1.Status)/$($bad2.Status) $($bad1.Body)"
        $login = Invoke-WebAdmin 'POST' '/api/login' ('{"secret":"' + $token + '"}')
        $setCookie = "$($login.Headers['Set-Cookie'])"
        if ($setCookie -match 'gw_admin=([^;]+)') { $script:WebCookie = $Matches[1] }
        $script:WebCsrf = if ($login.Status -eq 200) { ($login.Body | ConvertFrom-Json).csrf } else { $null }
        Add-Result 'admin_web' 'the right token logs in: session cookie HttpOnly + SameSite=Strict, CSRF token in the answer' ($login.Status -eq 200 -and $setCookie -match 'HttpOnly' -and $setCookie -match 'SameSite=Strict' -and "$($script:WebCsrf)".Length -ge 40) "status $($login.Status), cookie '$($setCookie -replace 'gw_admin=[^;]+', 'gw_admin=...')'"
        Start-Game 'webwim' @("--join=$wjoin", '--name=Wim', '--mp-test=walk', '--mp-time=150', '--mp-only=admin_web', "--saves=$RunDir\webwim_saves", "--settings=$setWW") | Out-Null
        $wim = $null
        $end = (Get-Date).AddSeconds(120)
        while ((Get-Date) -lt $end) {
            $st = Invoke-WebAdmin 'GET' '/api/status'
            if ($st.Status -eq 200) { $wim = @(($st.Body | ConvertFrom-Json).players | Where-Object { $_.name -eq 'Wim' }) | Select-Object -First 1 }
            if ($wim) { break }
            Start-Sleep -Seconds 1
        }
        Add-Result 'admin_web' 'the status lists the guest Wim with id, ping and role' ([bool]$wim -and $wim.playerId -eq 'c0000000000000000000000000000042' -and $wim.role -eq 'Spieler') "$(if ($wim) { $wim | ConvertTo-Json -Compress } else { 'not listed' })"
        $noCsrf = Invoke-WebAdmin 'POST' '/api/kick' ('{"netId":' + $(if ($wim) { $wim.netId } else { 2 }) + '}') -NoCsrf
        Add-Result 'admin_web' 'a POST without the CSRF token is refused (403) and does not kick' ($noCsrf.Status -eq 403 -and -not (Get-Line 'websrv' "^\[server\] 'Wim' #\d+ left")) "status $($noCsrf.Status) $($noCsrf.Body)"
        $say = Invoke-WebAdmin 'POST' '/api/say' '{"text":"Hallo aus dem Web"}'
        $sayLine = Wait-Line 'websrv' '^\[chat\] Server: Hallo aus dem Web' 10
        $motd = Invoke-WebAdmin 'POST' '/api/settings' '{"motd":"Neue Begruessung"}'
        $motdSaved = ([IO.File]::ReadAllText($wcfg) | ConvertFrom-Json).motd
        # 0.47.1: difficulty of the AI villages in the panel and in server.json
        $ai0 = (Invoke-WebAdmin 'GET' '/api/settings').Body | ConvertFrom-Json
        $aiBad = Invoke-WebAdmin 'POST' '/api/settings' '{"aiVillages":"albtraum"}'
        $aiSet = Invoke-WebAdmin 'POST' '/api/settings' '{"aiVillages":"hard"}'
        $ai1 = (Invoke-WebAdmin 'GET' '/api/settings').Body | ConvertFrom-Json
        $aiSaved = ([IO.File]::ReadAllText($wcfg) | ConvertFrom-Json).aiVillages
        Add-Result 'admin_web' 'the panel changes the difficulty of the AI villages in server.json, refuses an unknown one' ($ai0.aiVillages -eq 'world' -and $ai0.aiVillagesWorld -eq 'Mittel' -and $aiBad.Body -match 'keine Schwierigkeit' -and $aiSet.Status -eq 200 -and $ai1.aiVillages -eq 'hard' -and $aiSaved -eq 'hard') "$($ai0.aiVillages)/$($ai0.aiVillagesWorld) -> $($ai1.aiVillages), file $aiSaved; $($aiBad.Body)"
        Add-Result 'admin_web' 'the panel sends a chat message and changes the greeting in server.json' ($say.Status -eq 200 -and [bool]$sayLine -and $motd.Status -eq 200 -and $motdSaved -eq 'Neue Begruessung') "$($say.Body) | $sayLine | $($motd.Body) | motd '$motdSaved'"
        if ($wim) {
            $kick = Invoke-WebAdmin 'POST' '/api/kick' ('{"netId":' + $wim.netId + ',"reason":"Webtest"}')
            $wimLost = Wait-Line 'webwim' '^\[net\] connection lost: ' 30
            $srvKick = Wait-Line 'websrv' "^\[server\] 'Wim' #\d+ left \(kicked\)" 10
            Add-Result 'admin_web' 'the panel kicks Wim; he sees the German reason' ($kick.Status -eq 200 -and "$wimLost" -match 'Grund: Webtest' -and [bool]$srvKick) "$($kick.Body) | $wimLost | $srvKick"
        } else { Add-Result 'admin_web' 'the panel kicks Wim; he sees the German reason' $false 'Wim never joined' }
        $log = Invoke-WebAdmin 'GET' '/api/log?lines=300'
        Add-Result 'admin_web' 'the log view shows the server log' ($log.Status -eq 200 -and $log.Body -match '\[server\] ready') "status $($log.Status), $($log.Body.Length) bytes"
        $stop = Invoke-WebAdmin 'POST' '/api/stop' '{}'
        $stopped = Wait-Exit 'websrv' 90
        Add-Result 'admin_web' 'the panel stops the server (saved, exit code 0)' ($stop.Status -eq 200 -and $stopped -and $script:Procs['websrv'].ExitCode -eq 0 -and [bool](Get-Line 'websrv' "^\[server\] saved world 'WebTest' \(shutdown\)")) "$($stop.Body) | exit $($script:Procs['websrv'].ExitCode)"
    }
    if (-not $script:Procs['websrv'].HasExited) { Stop-Process -Id $script:Procs['websrv'].Id -Force -ErrorAction SilentlyContinue }
    if ($script:Procs['webwim']) { Wait-Exit 'webwim' 60 | Out-Null }
    $auditPath = Join-Path $wcfgDir 'webadmin.log'
    $audit = if (Test-Path $auditPath) { [IO.File]::ReadAllText($auditPath) } else { '' }
    Add-Result 'admin_web' 'webadmin.log records failed and good logins, CSRF refusal, chat, settings, kick and stop (never the token)' ($audit -match 'login failed' -and $audit -match 'login ok \(Token\)' -and $audit -match 'CSRF' -and $audit -match '/say Hallo' -and $audit -match 'settings: motd' -and $audit -match '/kick #\d+ Webtest' -and $audit -match ' stop' -and ($token.Length -eq 0 -or $audit -notmatch $token)) (($audit -split "`r?`n" | Select-Object -Last 3) -join ' | ')
    Test-Errors 'admin_web' @('websrv', 'webwim')
}

# ---------------------------------------------------------------- 0.19 player factions and diplomacy (stage 49)

# A third dedicated server (PvP off, the default) with two players: each founds a faction and sees separate stocks;
# Dora proposes an alliance and Emil accepts; Dora offers wood for stone and Emil accepts (both stocks change); Dora
# declares war and her blows on Emil's worker and town centre are refused. The server saves entities/teams.json.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'diplomacy') {
    $dport = Get-FreeUdpPort
    $djoin = "127.0.0.1:$dport"
    $setDS = Write-Settings 'dsrv' 'Server' 'f0000000000000000000000000000049'
    $setDA = Write-Settings 'dipa' 'Dora' 'a0000000000000000000000000000049'
    $setDB = Write-Settings 'dipb' 'Emil' 'b0000000000000000000000000000049'
    $dStop = Join-Path $RunDir 'diplomacy_stop.txt'
    Start-Game 'dsrv' @('--server', '--world=DiploTest', '--seed=49', '--size=4000', "--port=$dport", '--bind=127.0.0.1',
        "--saves=$RunDir\dsrv_saves", "--settings=$setDS", "--stop-file=$dStop", '--quit-after=400', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $dReady = Wait-Line 'dsrv' '^\[server\] ready' 90
    Add-Result 'diplomacy' 'server for the diplomacy test starts (PvP off by default)' ([bool]$dReady -and [bool](Get-Line 'dsrv' '^\[diplomacy\] .*pvp off')) "$dReady | $(Get-Line 'dsrv' '^\[diplomacy\] ')"
    if ($dReady) {
        Start-Game 'dipa' @("--join=$djoin", '--name=Dora', '--mp-test=dipa', '--mp-time=200', "--saves=$RunDir\dipa_saves", "--settings=$setDA") | Out-Null
        Start-Game 'dipb' @("--join=$djoin", '--name=Emil', '--mp-test=dipb', '--mp-time=200', "--saves=$RunDir\dipb_saves", "--settings=$setDB") | Out-Null
        Wait-Exit 'dipa' 300 | Out-Null
        Wait-Exit 'dipb' 120 | Out-Null
        foreach ($n in @(@('dipa', 'Dora'), @('dipb', 'Emil'))) {
            $who = $n[1]
            $t = Get-Line $n[0] '^\[mp\] diplomacy: teams '
            Add-Result 'diplomacy' "$who founds a faction (own town centre) and sees separate stocks" ([bool]("$t" -match 'ok=True')) "$t"
            $al = Get-Line $n[0] '^\[mp\] diplomacy: alliance '
            Add-Result 'diplomacy' "$who sees the alliance" ([bool]("$al" -match 'ok=True')) "$al"
            $tr = Get-Line $n[0] '^\[mp\] diplomacy: trade '
            Add-Result 'diplomacy' "$who sees the trade complete (hero inventory changed, stockpile untouched)" ([bool]("$tr" -match 'ok=True')) "$tr"
            $gone = Get-Line $n[0] '^\[mp\] diplomacy: gone goods '
            Add-Result 'diplomacy' "$who sees a trade fail whose offered goods are gone (0.31)" ([bool]("$gone" -match 'ok=True')) "$gone"
            $w = Get-Line $n[0] '^\[mp\] diplomacy: window '
            Add-Result 'diplomacy' "$who's window shows both factions" ([bool]("$w" -match 'ok=True')) "$w"
        }
        $pv = Get-Line 'dipa' '^\[mp\] diplomacy: pvp='
        Add-Result 'diplomacy' 'with PvP off, Dora''s attacks on Emil''s worker and town centre are refused (war declared)' ([bool]("$pv" -match 'ok=True')) "$pv"
        $ws = Get-Line 'dipb' '^\[mp\] diplomacy: war seen'
        Add-Result 'diplomacy' 'Emil sees the war; his worker and town centre stay unharmed' ([bool]("$ws" -match 'ok=True')) "$ws"
        $srvTrade = Get-Line 'dsrv' '^\[diplomacy\] #\d+ accepted trade \d+: team \d+ gave item\.wood=10, team \d+ gave item\.stone=5'
        $srvAlly = Get-Line 'dsrv' '^\[diplomacy\] #\d+ accepted (alliance )?\d+-\d+ stance=alliance'
        $srvRefused = @(Read-Log 'dsrv' | Where-Object { $_ -match '^\[diplomacy\] #\d+ refused hit on .*PvP ist auf diesem Server ausgeschaltet' }).Count
        Add-Result 'diplomacy' 'the server applied alliance and trade and refused both blows' ([bool]$srvTrade -and [bool]$srvAlly -and $srvRefused -ge 2) "$srvAlly | $srvTrade | refused $srvRefused"
        $srvGone = Get-Line 'dsrv' '^\[diplomacy\] #\d+ refused trade \d+: Handel gescheitert'
        Add-Result 'diplomacy' 'the server refused the trade whose goods were gone (0.31: carried goods only)' ([bool]$srvGone) "$srvGone"
    }
    [IO.File]::WriteAllText($dStop, 'stop')
    Wait-Exit 'dsrv' 90 | Out-Null
    if ($dReady) {
        $dWorld = Get-ChildItem "$RunDir\dsrv_saves" -Recurse -Directory -Filter 'World_*' -ErrorAction SilentlyContinue | Select-Object -First 1
        $tfile = if ($dWorld) { Join-Path $dWorld.FullName 'entities/teams.json' } else { '' }
        $tjson = if ($tfile -and (Test-Path $tfile)) { [IO.File]::ReadAllText($tfile) } else { '' }
        Add-Result 'diplomacy' 'server saves the factions and the war (entities/teams.json)' ([bool]($tjson -match 'Nordbund' -and $tjson -match '"stance":\s*2')) "$tfile"
    }
    Test-Errors 'diplomacy' @('dsrv', 'dipa', 'dipb')
}

# ---------------------------------------------------------------- 0.30 clans: members control everything (stage 49)

# A dedicated server with two players: Clara founds "Eichenbund", places a chest with stone and invites Bruno from the
# player list; Bruno sees the prompt, joins and travels to the clan. Bruno changes the clan's job priorities, starts
# research, takes the stone out of Clara's chest and builds - all accepted, Clara sees it (and "[Eichenbund]" over
# Bruno). Clara kicks Bruno; as a non-member his attempts on the clan's chest and his former building are refused.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'clan') {
    $cport = Get-FreeUdpPort
    $cjoin = "127.0.0.1:$cport"
    $setCS = Write-Settings 'csrv' 'Server' 'f0000000000000000000000000000021'
    $setCA = Write-Settings 'clana' 'Clara' 'a0000000000000000000000000000021'
    $setCB = Write-Settings 'clanb' 'Bruno' 'b0000000000000000000000000000021'
    $cStop = Join-Path $RunDir 'clan_stop.txt'
    Start-Game 'csrv' @('--server', '--world=ClanTest', '--seed=21', '--size=4000', "--port=$cport", '--bind=127.0.0.1',
        "--saves=$RunDir\csrv_saves", "--settings=$setCS", "--stop-file=$cStop", '--quit-after=400', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $cReady = Wait-Line 'csrv' '^\[server\] ready' 90
    Add-Result 'clan' 'server for the clan test starts' ([bool]$cReady) "$cReady"
    if ($cReady) {
        Start-Game 'clana' @("--join=$cjoin", '--name=Clara', '--mp-test=clana', '--mp-time=220', "--saves=$RunDir\clana_saves", "--settings=$setCA") | Out-Null
        Start-Game 'clanb' @("--join=$cjoin", '--name=Bruno', '--mp-test=clanb', '--mp-time=220', "--saves=$RunDir\clanb_saves", "--settings=$setCB") | Out-Null
        Wait-Exit 'clana' 320 | Out-Null
        Wait-Exit 'clanb' 120 | Out-Null
        $checks = @(
            @('clana', '^\[mp\] clan: founded ', 'Clara founds the clan and places a chest with stone'),
            @('clana', '^\[mp\] clan: member joined=', 'Clara sees Bruno join and "[Eichenbund]" over his head'),
            @('clanb', '^\[mp\] clan: invitation seen=', 'Bruno gets the invitation prompt'),
            @('clanb', '^\[mp\] clan: joined=', 'Bruno joins and travels to the clan''s town centre'),
            @('clanb', '^\[mp\] clan: member changed job priority', 'Bruno changes the clan''s job priorities (accepted)'),
            @('clanb', '^\[mp\] clan: member started research', 'Bruno starts research for the clan (accepted)'),
            @('clanb', '^\[mp\] clan: member took from the leader''s chest', 'Bruno opens Clara''s chest and takes the stone (accepted)'),
            @('clanb', '^\[mp\] clan: member built ', 'Bruno builds for the clan (accepted)'),
            @('clana', '^\[mp\] clan: leader sees the member''s work', 'Clara sees priorities, research, chest and building change'),
            @('clana', '^\[mp\] clan: kicked=', 'Clara kicks Bruno'),
            @('clanb', '^\[mp\] clan: after the kick ', 'after the kick Bruno (non-member) is refused on the clan''s things'),
            @('clana', '^\[mp\] clan: window shows ', 'Clara''s clan window shows clan, rank and setting')
        )
        foreach ($c in $checks) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'clan' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
        $srvJoin = Get-Line 'csrv' '^\[diplomacy\] #\d+ joined team \d+.*travelled'
        $srvKick = Get-Line 'csrv' '^\[diplomacy\] #\d+ kicked #\d+ from team \d+'
        $srvRefused = @(Read-Log 'csrv' | Where-Object { $_ -match '^\[diplomacy\] #\d+ refused \w+Command on #\d+ of team \d+: Das geh' }).Count
        Add-Result 'clan' 'the server applied join (with travel) and kick and refused the non-member' ([bool]$srvJoin -and [bool]$srvKick -and $srvRefused -ge 1) "$srvJoin | $srvKick | refused $srvRefused"
    }
    [IO.File]::WriteAllText($cStop, 'stop')
    Wait-Exit 'csrv' 90 | Out-Null
    if ($cReady) {
        $cWorld = Get-ChildItem "$RunDir\csrv_saves" -Recurse -Directory -Filter 'World_*' -ErrorAction SilentlyContinue | Select-Object -First 1
        $cfile = if ($cWorld) { Join-Path $cWorld.FullName 'entities/teams.json' } else { '' }
        $cjson = if ($cfile -and (Test-Path $cfile)) { [IO.File]::ReadAllText($cfile) } else { '' }
        Add-Result 'clan' 'server saves the clan with leader and setting (entities/teams.json)' ([bool]($cjson -match 'Eichenbund' -and $cjson -match '"membersMayAll":\s*true')) "$cfile"
    }
    Test-Errors 'clan' @('csrv', 'clana', 'clanb')
}

# ---------------------------------------------------------------- 0.43 clans: first-clan start stock, resting clans

# Clara founds a clan (start stock) and leaves; founding again is refused (waiting time), after the wait (debug op) the
# second clan has no start stock. Bruno (stranger) cannot join or ask the resting clan; Clara returns (former member),
# her second clan merges with no goods (src/Tour/TourClan43.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'clan43') {
    $kport = Get-FreeUdpPort
    $kjoin = "127.0.0.1:$kport"
    $setKS = Write-Settings 'ksrv' 'Server' 'f0000000000000000000000000000043'
    $setKA = Write-Settings 'c43a' 'Clara' 'a0000000000000000000000000000043'
    $setKB = Write-Settings 'c43b' 'Bruno' 'b0000000000000000000000000000043'
    $kStop = Join-Path $RunDir 'clan43_stop.txt'
    Start-Game 'ksrv' @('--server', '--world=Clan43Test', '--seed=43', '--size=4000', "--port=$kport", '--bind=127.0.0.1',
        "--saves=$RunDir\ksrv_saves", "--settings=$setKS", "--stop-file=$kStop", '--quit-after=300', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $kReady = Wait-Line 'ksrv' '^\[server\] ready' 90
    Add-Result 'clan43' 'server for the 0.43 clan test starts' ([bool]$kReady) "$kReady"
    if ($kReady) {
        Start-Game 'c43a' @("--join=$kjoin", '--name=Clara', '--mp-test=c43a', '--mp-time=180', "--saves=$RunDir\c43a_saves", "--settings=$setKA") | Out-Null
        Start-Game 'c43b' @("--join=$kjoin", '--name=Bruno', '--mp-test=c43b', '--mp-time=180', "--saves=$RunDir\c43b_saves", "--settings=$setKB") | Out-Null
        Wait-Exit 'c43a' 260 | Out-Null
        Wait-Exit 'c43b' 120 | Out-Null
        $checks = @(
            @('c43a', '^\[mp\] clan43: founded the first clan', 'Clara founds her first clan (start stock)'),
            @('c43a', '^\[mp\] clan43: left, clan rests', 'Clara leaves, the clan rests, founding again at once is refused'),
            @('c43a', '^\[mp\] clan43: second clan without start stock', 'after the wait the second clan comes without start stock'),
            @('c43b', '^\[mp\] clan43: stranger refused', 'Bruno (stranger) cannot join or ask the resting clan; the window says so'),
            @('c43a', '^\[mp\] clan43: former member returned', 'Clara returns to her first clan; the second merges'),
            @('c43b', '^\[mp\] clan43: the former member is back', 'Bruno sees her back and stays outside')
        )
        foreach ($c in $checks) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'clan43' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
        $kFirst = Get-Line 'ksrv' "^\[diplomacy\] #\d+ founded team \d+ 'Ahornbund' .*start stock=True"
        $kSecond = Get-Line 'ksrv' "^\[diplomacy\] #\d+ founded team \d+ 'Birkenbund' .*start stock=False"
        $kMerge = Get-Line 'ksrv' '^\[diplomacy\] #\d+ joined team \d+ merged team \d+ into \d+: buildings=\d+ workers=\d+ goods=0'
        $kRefused = @(Read-Log 'ksrv' | Where-Object { $_ -match '^\[diplomacy\] #\d+ refused (join|request): Dieser Clan ist verlassen' }).Count
        Add-Result 'clan43' 'the server gives the start stock once, merges the second clan with no goods and refuses the stranger' ([bool]$kFirst -and [bool]$kSecond -and [bool]$kMerge -and $kRefused -ge 2) "$kFirst | $kSecond | $kMerge | refused $kRefused"
    }
    [IO.File]::WriteAllText($kStop, 'stop')
    Wait-Exit 'ksrv' 90 | Out-Null
    if ($kReady) {
        $kWorld = Get-ChildItem "$RunDir\ksrv_saves" -Recurse -Directory -Filter 'World_*' -ErrorAction SilentlyContinue | Select-Object -First 1
        $kfile = if ($kWorld) { Join-Path $kWorld.FullName 'entities/teams.json' } else { '' }
        $kjson = if ($kfile -and (Test-Path $kfile)) { [IO.File]::ReadAllText($kfile) } else { '' }
        Add-Result 'clan43' 'server saves the foundings and former members (entities/teams.json)' ([bool]($kjson -match '"founded"' -and $kjson -match '"formerMembers"')) "$kfile"
    }
    Test-Errors 'clan43' @('ksrv', 'c43a', 'c43b')
}

# ---------------------------------------------------------------- 0.47 AI villages: an abandoned clan is played on by the AI

# Clara founds a clan and leaves; the rest is ended (debug op) and the AI takes the clan over and builds with ordinary
# commands; Bruno sees "KI-Dorf" with age and strength in his clan window and the village's buildings (src/Tour/TourAiVillage47.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'ai47') {
    $aport = Get-FreeUdpPort
    $ajoin = "127.0.0.1:$aport"
    $setAS = Write-Settings 'a47srv' 'Server' 'f0000000000000000000000000000047'
    $setAA = Write-Settings 'a47a' 'Clara' 'a0000000000000000000000000000047'
    $setAB = Write-Settings 'a47b' 'Bruno' 'b0000000000000000000000000000047'
    $aStop = Join-Path $RunDir 'ai47_stop.txt'
    Start-Game 'a47srv' @('--server', '--world=Ai47Test', '--seed=47', '--size=4000', "--port=$aport", '--bind=127.0.0.1',
        "--saves=$RunDir\a47srv_saves", "--settings=$setAS", "--stop-file=$aStop", '--quit-after=300', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $aReady = Wait-Line 'a47srv' '^\[server\] ready' 90
    Add-Result 'ai47' 'server for the 0.47 AI village test starts' ([bool]$aReady) "$aReady"
    if ($aReady) {
        Start-Game 'a47a' @("--join=$ajoin", '--name=Clara', '--mp-test=a47a', '--mp-time=180', "--saves=$RunDir\a47a_saves", "--settings=$setAA") | Out-Null
        Start-Game 'a47b' @("--join=$ajoin", '--name=Bruno', '--mp-test=a47b', '--mp-time=180', "--saves=$RunDir\a47b_saves", "--settings=$setAB") | Out-Null
        Wait-Exit 'a47a' 260 | Out-Null
        Wait-Exit 'a47b' 120 | Out-Null
        $checks = @(
            @('a47a', '^\[mp\] ai47: clan left, after the rest the AI took over', 'Clara leaves her clan; after the rest the AI takes it over (Mittel)'),
            @('a47a', '^\[mp\] ai47: the AI village builds', 'the AI village places buildings with ordinary commands'),
            @('a47b', '^\[mp\] ai47: second player sees the AI village', 'Bruno sees KI-Dorf, age and strength in the clan window (no join button)'),
            @('a47b', '^\[mp\] ai47: second player sees the AI build', 'Bruno sees the buildings of the AI village')
        )
        foreach ($c in $checks) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'ai47' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
        $aTake = Get-Line 'a47srv' "^\[diplomacy\] team \d+ 'Eschenbund' taken over by the AI \(Mittel\)"
        Add-Result 'ai47' 'the server logs the takeover' ([bool]$aTake) "$aTake"
    }
    [IO.File]::WriteAllText($aStop, 'stop')
    Wait-Exit 'a47srv' 90 | Out-Null
    if ($aReady) {
        $aWorld = Get-ChildItem "$RunDir\a47srv_saves" -Recurse -Directory -Filter 'World_*' -ErrorAction SilentlyContinue | Select-Object -First 1
        $afile = if ($aWorld) { Join-Path $aWorld.FullName 'entities/teams.json' } else { '' }
        $ajson = if ($afile -and (Test-Path $afile)) { [IO.File]::ReadAllText($afile) } else { '' }
        Add-Result 'ai47' 'server saves the AI village (entities/teams.json "ai")' ([bool]($ajson -match '"ai"\s*:\s*\{')) "$afile"
    }
    Test-Errors 'ai47' @('a47srv', 'a47a', 'a47b')
}

# ---------------------------------------------------------------- 0.47 AI villages, relations: ally gets help, enemy is attacked

# Clara's abandoned clan becomes an AI village; her new clan is allied with it, Bruno founds a clan and declares war. Bandits at
# Clara's town centre bring the village's soldiers; then the village announces an attack on Bruno and marches (src/Tour/TourAiRelations47.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'ai47rel') {
    $rport = Get-FreeUdpPort
    $rjoin = "127.0.0.1:$rport"
    $setRS = Write-Settings 'a47rsrv' 'Server' 'f0000000000000000000000000004701'
    $setR1 = Write-Settings 'a47r1' 'Clara' 'a0000000000000000000000000004701'
    $setR2 = Write-Settings 'a47r2' 'Bruno' 'b0000000000000000000000000004701'
    $rStop = Join-Path $RunDir 'ai47rel_stop.txt'
    Start-Game 'a47rsrv' @('--server', '--world=Ai47RelTest', '--seed=47', '--size=4000', "--port=$rport", '--bind=127.0.0.1',
        "--saves=$RunDir\a47rsrv_saves", "--settings=$setRS", "--stop-file=$rStop", '--quit-after=360', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $rReady = Wait-Line 'a47rsrv' '^\[server\] ready' 90
    Add-Result 'ai47rel' 'server for the 0.47 AI relations test starts' ([bool]$rReady) "$rReady"
    if ($rReady) {
        Start-Game 'a47r1' @("--join=$rjoin", '--name=Clara', '--mp-test=a47r1', '--mp-time=240', "--saves=$RunDir\a47r1_saves", "--settings=$setR1") | Out-Null
        Start-Game 'a47r2' @("--join=$rjoin", '--name=Bruno', '--mp-test=a47r2', '--mp-time=240', "--saves=$RunDir\a47r2_saves", "--settings=$setR2") | Out-Null
        Wait-Exit 'a47r1' 320 | Out-Null
        Wait-Exit 'a47r2' 120 | Out-Null
        $checks = @(
            @('a47r1', '^\[mp\] ai47rel: Clara''s clan became an AI village', 'the AI village accepts Clara''s alliance at a good relation'),
            @('a47r2', '^\[mp\] ai47rel: Bruno declares war', 'Bruno declares war: the relation falls'),
            @('a47r1', '^\[mp\] ai47rel: bandits at Clara''s town centre', 'the allied village sends soldiers to Clara''s town centre'),
            @('a47r1', '^\[mp\] ai47rel: the helpers go home', 'the helpers go home when Clara is safe'),
            @('a47r2', '^\[mp\] ai47rel: the village announces an attack', 'the village announces an attack on Bruno'),
            @('a47r2', '^\[mp\] ai47rel: after the warning the soldiers march', 'after the warning the soldiers march on Bruno')
        )
        foreach ($c in $checks) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'ai47rel' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
        $rHelp = Get-Line 'a47rsrv' '^\[ai47\] team \d+ help \d+ '
        Add-Result 'ai47rel' 'the server logs the help' ([bool]$rHelp) "$rHelp"
        $rAtt = Get-Line 'a47rsrv' '^\[ai47\] team \d+ attack \d+ \d+'
        Add-Result 'ai47rel' 'the server logs the attack' ([bool]$rAtt) "$rAtt"
    }
    [IO.File]::WriteAllText($rStop, 'stop')
    Wait-Exit 'a47rsrv' 90 | Out-Null
    Test-Errors 'ai47rel' @('a47rsrv', 'a47r1', 'a47r2')
}

# ---------------------------------------------------------------- 0.30 military (troops, Kaserne, commands by team)

# A dedicated server with two players of team 1: Mia puts up a Kaserne (debug), trains two Krieger from the stockpile,
# moves them and sets them defensive; Ole (same team) holds and moves the same soldiers and Mia sees it; then Ole founds
# an own faction and his orders for those soldiers are refused (notice) and change nothing.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'military') {
    $mport = Get-FreeUdpPort
    $mjoin = "127.0.0.1:$mport"
    $setMS = Write-Settings 'msrv' 'Server' 'f0000000000000000000000000000051'
    $setMA = Write-Settings 'mila' 'Mia' 'a0000000000000000000000000000051'
    $setMB = Write-Settings 'milb' 'Ole' 'b0000000000000000000000000000051'
    $mStop = Join-Path $RunDir 'military_stop.txt'
    Start-Game 'msrv' @('--server', '--world=MilTest', '--seed=51', '--size=4000', "--port=$mport", '--bind=127.0.0.1',
        "--saves=$RunDir\msrv_saves", "--settings=$setMS", "--stop-file=$mStop", '--quit-after=520', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $mReady = Wait-Line 'msrv' '^\[server\] ready' 90
    Add-Result 'military' 'server for the military test starts' ([bool]$mReady) "$mReady"
    if ($mReady) {
        Start-Game 'mila' @("--join=$mjoin", '--name=Mia', '--mp-test=mila', '--mp-time=300', "--saves=$RunDir\mila_saves", "--settings=$setMA") | Out-Null
        Start-Game 'milb' @("--join=$mjoin", '--name=Ole', '--mp-test=milb', '--mp-time=200', "--saves=$RunDir\milb_saves", "--settings=$setMB") | Out-Null
        Wait-Exit 'mila' 400 | Out-Null
        Wait-Exit 'milb' 120 | Out-Null
        $tr = Get-Line 'mila' '^\[mp\] military: train '
        Add-Result 'military' 'Mia trains two Krieger at the Kaserne (paid from the stockpile)' ([bool]("$tr" -match 'ok=True')) "$tr"
        $cm = Get-Line 'mila' '^\[mp\] military: commands '
        Add-Result 'military' 'Mia moves them and sets them defensive' ([bool]("$cm" -match 'ok=True')) "$cm"
        $mb = Get-Line 'milb' '^\[mp\] military: member '
        Add-Result 'military' 'Ole (same team) holds and moves the same soldiers' ([bool]("$mb" -match 'ok=True')) "$mb"
        $os = Get-Line 'mila' '^\[mp\] military: other member'
        Add-Result 'military' 'Mia sees the orders of her team mate' ([bool]("$os" -match 'ok=True')) "$os"
        $rf = Get-Line 'milb' '^\[mp\] military: other faction '
        Add-Result 'military' 'after founding an own faction Ole''s orders are refused (notice, soldiers unchanged)' ([bool]("$rf" -match 'ok=True')) "$rf"
        $kp = Get-Line 'mila' '^\[mp\] military: after the other faction'
        Add-Result 'military' 'Mia''s soldiers kept her team''s orders' ([bool]("$kp" -match 'ok=True')) "$kp"
        $srvQ = Get-Line 'msrv' '^\[military\] #\d+ team 1 queued 2 troop\.warrior'
        $srvT = @(Read-Log 'msrv' | Where-Object { $_ -match '^\[military\] team 1 trained troop\.warrior' }).Count
        $srvR = Get-Line 'msrv' '^\[military\] #\d+ refused stance for 2 soldiers of team 1'
        Add-Result 'military' 'the server trained both and refused the foreign faction''s order' ([bool]$srvQ -and $srvT -ge 2 -and [bool]$srvR) "$srvQ | trained $srvT | $srvR"
        # 0.34 military control: four stances, patrol through several points, only archers garrison towers.
        $st = Get-Line 'mila' '^\[mp\] military: stances '
        Add-Result 'military' 'Mia switches the 0.34 stances (Fliehen, Standhaft, Angreifen) and the hold flag; the mirror sees them' ([bool]("$st" -match 'ok=True')) "$st"
        $pp = Get-Line 'mila' '^\[mp\] military: patrol points '
        Add-Result 'military' 'a patrol through three points arrives with its route and walks on to the next point' ([bool]("$pp" -match 'ok=True')) "$pp"
        $tw = Get-Line 'mila' '^\[mp\] military: tower '
        Add-Result 'military' 'an archer climbs into a watchtower (garrison synced), the Krieger does not, a worker is refused' ([bool]("$tw" -match 'ok=True')) "$tw"
        $srvG = Get-Line 'msrv' '^\[military\] #\d+ team 1 garrison #\d+ building\.watchtower archers=1'
        Add-Result 'military' 'the server garrisoned the tower with the archer' ([bool]$srvG) "$srvG"
    }
    [IO.File]::WriteAllText($mStop, 'stop')
    Wait-Exit 'msrv' 90 | Out-Null
    Test-Errors 'military' @('msrv', 'mila', 'milb')
}

# ---------------------------------------------------------------- 0.33 military: Reiter, warbands, Rammbock (groups cavalry, raids, siege)

# A dedicated server with PvP on and two players of team 1. cavalry: Reni builds a Stall (debug, "Handwerk" age), training
# a Reiter is refused until she researched "Reiterei" there; then two Reiter come out and Bodo sees them. raids: a
# warband (2 bandit warriors, 1 bandit archer) comes; both see its kinds, Bodo sees the archer's arrows, the soldiers beat
# it. siege: Bodo founds "Burgmark" and puts up a Kaserne; Reni's Rammbock order on it is refused while there is no war,
# after Bodo's declaration of war the ram beats the Kaserne and Bodo sees its health drop.
$sgKeys = @('cavalry', 'siege', 'raids')
if ($script:OnlyKeys.Count -eq 0 -or ($sgKeys | Where-Object { $script:OnlyKeys -contains $_ })) {
    $gport = Get-FreeUdpPort
    $gjoin = "127.0.0.1:$gport"
    $setGS = Write-Settings 'sgsrv' 'Server' 'f0000000000000000000000000000071'
    $setGA = Write-Settings 'sga' 'Reni' 'a0000000000000000000000000000071'
    $setGB = Write-Settings 'sgb' 'Bodo' 'b0000000000000000000000000000071'
    $gStop = Join-Path $RunDir 'siege_stop.txt'
    Start-Game 'sgsrv' @('--server', '--world=SiegeTest', '--seed=71', '--size=4000', "--port=$gport", '--bind=127.0.0.1', '--pvp=on',
        "--saves=$RunDir\sgsrv_saves", "--settings=$setGS", "--stop-file=$gStop", '--quit-after=500', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $gReady = Wait-Line 'sgsrv' '^\[server\] ready' 90
    foreach ($g in $sgKeys) { Add-Result $g "server for the $g test starts (PvP on)" ([bool]$gReady) "$gReady" }
    if ($gReady) {
        Start-Game 'sga' @("--join=$gjoin", '--name=Reni', '--mp-test=sga', '--mp-time=300', "--saves=$RunDir\sga_saves", "--settings=$setGA") | Out-Null
        Start-Game 'sgb' @("--join=$gjoin", '--name=Bodo', '--mp-test=sgb', '--mp-time=300', "--saves=$RunDir\sgb_saves", "--settings=$setGB") | Out-Null
        Wait-Exit 'sga' 400 | Out-Null
        Wait-Exit 'sgb' 120 | Out-Null
        $ca = Get-Line 'sga' '^\[mp\] cavalry: locked'
        Add-Result 'cavalry' 'Reni: Reiter refused until "Reiterei" is researched at the Stall, then two are trained' ([bool]("$ca" -match 'ok=True')) "$ca"
        $cb = Get-Line 'sgb' '^\[mp\] cavalry: other sees'
        Add-Result 'cavalry' 'Bodo sees the two Reiter' ([bool]("$cb" -match 'ok=True')) "$cb"
        $cs = Get-Line 'sgsrv' '^\[military\] #\d+ refused train troop\.cavalry'
        $ct = @(Read-Log 'sgsrv' | Where-Object { $_ -match '^\[military\] team 1 trained troop\.cavalry' }).Count
        Add-Result 'cavalry' 'the server refused the locked Reiter and trained two after the research' ([bool]$cs -and $ct -ge 2) "$cs | trained $ct"
        $ra = Get-Line 'sga' '^\[mp\] raids: warband'
        Add-Result 'raids' 'Reni sees the warband (bandit warriors and archer) and the soldiers beat it' ([bool]("$ra" -match 'ok=True')) "$ra"
        $rb = Get-Line 'sgb' '^\[mp\] raids: other sees'
        Add-Result 'raids' 'Bodo sees the warband and the archer''s arrows' ([bool]("$rb" -match 'ok=True')) "$rb"
        $rs = Get-Line 'sgsrv' '^\[military\] raid \(debug -1\) against team 1: .* came=3 '
        Add-Result 'raids' 'the server sent the warband' ([bool]$rs) "$rs"
        $sa = Get-Line 'sga' '^\[mp\] siege: refused'
        Add-Result 'siege' 'Reni: the Rammbock order is refused without war and beats Bodo''s Kaserne after his declaration of war' ([bool]("$sa" -match 'ok=True')) "$sa"
        $sb = Get-Line 'sgb' '^\[mp\] siege: other clan'
        Add-Result 'siege' 'Bodo (own clan, war) sees his Kaserne lose health' ([bool]("$sb" -match 'ok=True')) "$sb"
        $sr = Get-Line 'sgsrv' '^\[military\] #\d+ refused siege on #\d+'
        $sh = Get-Line 'sgsrv' '^\[military\] ram #\d+ hit #\d+ building\.barracks for 5[05] '
        Add-Result 'siege' 'the server refused the siege without war and logged the ram''s blows' ([bool]$sr -and [bool]$sh) "$sr | $sh"
    }
    [IO.File]::WriteAllText($gStop, 'stop')
    Wait-Exit 'sgsrv' 90 | Out-Null
    foreach ($g in $sgKeys) { if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains $g) { Test-Errors $g @('sgsrv', 'sga', 'sgb'); break } }
}

# ---------------------------------------------------------------- 0.34 conquest: bandit camps and NPC settlements besieged (group conquest)

# A dedicated server with PvP on and two players of team 1. Reni calls a bandit camp and sends a Rammbock and three
# Krieger at it: the camp loses health and falls (loot), Bodo sees the hits and the ruin. At the nearest settlement
# Reni's ram order is refused without war; she declares war, the ram besieges a house, the rest is broken by debug and
# the settlement surrenders (tribute into Reni's stockpile); Bodo sees "unterworfen".
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'conquest') {
    $qport = Get-FreeUdpPort
    $qjoin = "127.0.0.1:$qport"
    $setQS = Write-Settings 'cqsrv' 'Server' 'f0000000000000000000000000000072'
    $setQA = Write-Settings 'cqa' 'Reni' 'a0000000000000000000000000000072'
    $setQB = Write-Settings 'cqb' 'Bodo' 'b0000000000000000000000000000072'
    $qStop = Join-Path $RunDir 'conquest_stop.txt'
    Start-Game 'cqsrv' @('--server', '--world=ConquestTest', '--seed=72', '--size=4000', "--port=$qport", '--bind=127.0.0.1', '--pvp=on',
        "--saves=$RunDir\cqsrv_saves", "--settings=$setQS", "--stop-file=$qStop", '--quit-after=400', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $qReady = Wait-Line 'cqsrv' '^\[server\] ready' 90
    Add-Result 'conquest' 'server for the conquest test starts (PvP on)' ([bool]$qReady) "$qReady"
    if ($qReady) {
        Start-Game 'cqa' @("--join=$qjoin", '--name=Reni', '--mp-test=cqa', '--mp-time=260', "--saves=$RunDir\cqa_saves", "--settings=$setQA") | Out-Null
        Start-Game 'cqb' @("--join=$qjoin", '--name=Bodo', '--mp-test=cqb', '--mp-time=260', "--saves=$RunDir\cqb_saves", "--settings=$setQB") | Out-Null
        Wait-Exit 'cqa' 330 | Out-Null
        Wait-Exit 'cqb' 120 | Out-Null
        $qa = Get-Line 'cqa' '^\[mp\] conquest: camp '
        Add-Result 'conquest' 'Reni: ram and Krieger take the camp order, the camp loses health and falls, loot and notice' ([bool]("$qa" -match 'ok=True')) "$qa"
        $qb = Get-Line 'cqb' '^\[mp\] conquest: other sees camp'
        Add-Result 'conquest' 'Bodo sees the camp, the blows on it and the ruin' ([bool]("$qb" -match 'ok=True')) "$qb"
        $qs = Get-Line 'cqa' '^\[mp\] conquest: settlement '
        Add-Result 'conquest' 'Reni: the siege of a settlement is refused without war; after the declaration the ram besieges it, it surrenders and pays tribute' ([bool]("$qs" -match 'ok=True')) "$qs"
        $qo = Get-Line 'cqb' '^\[mp\] conquest: other sees settlement'
        Add-Result 'conquest' 'Bodo sees the settlement "unterworfen"' ([bool]("$qo" -match 'ok=True')) "$qo"
        $qr = Get-Line 'cqsrv' '^\[military\] #\d+ refused siege on settlement #\d+'
        $qd = Get-Line 'cqsrv' '^\[conquest\] camp #\d+ destroyed by team 1'
        $qu = Get-Line 'cqsrv' '^\[conquest\] settlement #\d+ surrendered to team 1'
        Add-Result 'conquest' 'the server refused the siege without war, logged the destroyed camp and the surrender' ([bool]$qr -and [bool]$qd -and [bool]$qu) "$qr | $qd | $qu"
    }
    [IO.File]::WriteAllText($qStop, 'stop')
    Wait-Exit 'cqsrv' 90 | Out-Null
    Test-Errors 'conquest' @('cqsrv', 'cqa', 'cqb')
}

# ---------------------------------------------------------------- towns: raid warning, ruins, takeover (group towns)

# A dedicated server and two players of team 1. Reni announces a raid (debug), both see the countdown; she burns a house
# down and clears its ruin, both follow; a settlement that surrendered (debug) is taken over, both own its buildings.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'towns') {
    $twport = Get-FreeUdpPort
    $twjoin = "127.0.0.1:$twport"
    $setTwS = Write-Settings 'twsrv' 'Server' 'f0000000000000000000000000000041'
    $setTwA = Write-Settings 'twa' 'Reni' 'a0000000000000000000000000000041'
    $setTwB = Write-Settings 'twb' 'Bodo' 'b0000000000000000000000000000041'
    $twStop = Join-Path $RunDir 'towns_stop.txt'
    Start-Game 'twsrv' @('--server', '--world=TownsTest', '--seed=72', '--size=4000', "--port=$twport", '--bind=127.0.0.1',
        "--saves=$RunDir\twsrv_saves", "--settings=$setTwS", "--stop-file=$twStop", '--quit-after=400', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $twReady = Wait-Line 'twsrv' '^\[server\] ready' 90
    Add-Result 'towns' 'server for the towns test starts' ([bool]$twReady) "$twReady"
    if ($twReady) {
        # 0.47 (r47b): Bodo first and in the game, then Reni (she waits for two players and starts): loading slowly he missed the raid and the ruin.
        Start-Game 'twb' @("--join=$twjoin", '--name=Bodo', '--mp-test=twb', '--mp-time=260', "--saves=$RunDir\twb_saves", "--settings=$setTwB") | Out-Null
        Wait-Line 'twb' '^\[mp\] joined as' 300 | Out-Null
        Start-Game 'twa' @("--join=$twjoin", '--name=Reni', '--mp-test=twa', '--mp-time=260', "--saves=$RunDir\twa_saves", "--settings=$setTwA") | Out-Null
        Wait-Exit 'twa' 330 | Out-Null
        Wait-Exit 'twb' 120 | Out-Null
        foreach ($who in @(@('twa', 'Reni'), @('twb', 'Bodo'))) {
            $twr = Get-Line $who[0] '^\[mp\] towns: raid warning'
            Add-Result 'towns' "$($who[1]) gets the raid warning with its countdown" ([bool]("$twr" -match 'ok=True')) "$twr"
            $twu = Get-Line $who[0] '^\[mp\] towns: ruin seen'
            Add-Result 'towns' "$($who[1]) sees the ruin of the burnt house and that it is cleared" ([bool]("$twu" -match 'ok=True')) "$twu"
            $twt = Get-Line $who[0] '^\[mp\] towns: taken over'
            Add-Result 'towns' "$($who[1]) owns the buildings of the settlement taken over" ([bool]("$twt" -match 'ok=True')) "$twt"
        }
        $twl = Get-Line 'twsrv' '^\[conquest\] settlement #\d+ taken over by team 1'
        Add-Result 'towns' 'the server logged the takeover' ([bool]$twl) "$twl"
    }
    [IO.File]::WriteAllText($twStop, 'stop')
    Wait-Exit 'twsrv' 90 | Out-Null
    Test-Errors 'towns' @('twsrv', 'twa', 'twb')
}

# ---------------------------------------------------------------- 0.32 map waypoints (sharing decided by the server, not by distance)

# A dedicated server: Wanda founds "Wegbund", builds a marker post and makes it "Lager Nord" (Alle), sets "Geheimversteck"
# (Nur ich), "Clanlager" (Clan) and "Fernturm" (Alle, 1.7 km away) on the map. Kurt joins later: he sees exactly
# "Lager Nord" and "Fernturm" at once, without walking. Wanda invites
# him: he sees "Clanlager" at once and renames it (members may); Wanda sees the new name. Kurt leaves: "Clanlager" vanishes
# for him, his change of "Lager Nord" is refused. "Geheimversteck" never reaches Kurt's game.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'waypoints') {
    $wport = Get-FreeUdpPort
    $wjoin = "127.0.0.1:$wport"
    $setWS = Write-Settings 'wsrv' 'Server' 'f0000000000000000000000000000061'
    $setWA = Write-Settings 'wpa' 'Wanda' 'a0000000000000000000000000000061'
    $setWB = Write-Settings 'wpb' 'Kurt' 'b0000000000000000000000000000061'
    $wStop = Join-Path $RunDir 'waypoints_stop.txt'
    Start-Game 'wsrv' @('--server', '--world=WpTest', '--seed=61', '--size=4000', "--port=$wport", '--bind=127.0.0.1',
        "--saves=$RunDir\wsrv_saves", "--settings=$setWS", "--stop-file=$wStop", '--quit-after=400', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $wReady = Wait-Line 'wsrv' '^\[server\] ready' 90
    Add-Result 'waypoints' 'server for the waypoint test starts' ([bool]$wReady) "$wReady"
    if ($wReady) {
        Start-Game 'wpa' @("--join=$wjoin", '--name=Wanda', '--mp-test=wpa', '--mp-time=220', "--saves=$RunDir\wpa_saves", "--settings=$setWA") | Out-Null
        $placed = Wait-Line 'wpa' '^\[mp\] wp: placed ' 120
        Start-Game 'wpb' @("--join=$wjoin", '--name=Kurt', '--mp-test=wpb', '--mp-time=200', "--saves=$RunDir\wpb_saves", "--settings=$setWB") | Out-Null
        Wait-Exit 'wpa' 320 | Out-Null
        Wait-Exit 'wpb' 120 | Out-Null
        $checks = @(
            @('wpa', '^\[mp\] wp: placed ', 'Wanda builds a post ("Lager Nord", Alle) and sets a private and a clan waypoint'),
            @('wpb', '^\[mp\] wp: late join sees ', 'Kurt joins later: he sees exactly the public waypoints at once, also the one 1.7 km away'),
            @('wpb', '^\[mp\] wp: joined the clan', 'joining the clan shows its waypoint at once (the private one stays hidden)'),
            @('wpb', '^\[mp\] wp: member renamed ', 'a clan member renames the clan waypoint'),
            @('wpa', '^\[mp\] wp: member joined=', 'Wanda sees the member''s new name'),
            @('wpb', '^\[mp\] wp: after leaving ', 'after leaving the clan waypoint vanishes, the public one stays, changing it is refused'),
            @('wpa', '^\[mp\] wp: member left=', 'Wanda''s waypoints are unchanged')
        )
        foreach ($c in $checks) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'waypoints' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
        $leak = @(Read-Log 'wpb' | Where-Object { $_ -match 'Geheimversteck' }).Count
        $srvFull = Get-Line 'wsrv' '^\[waypoints\] #\d+ added waypoint #\d+ ''Geheimversteck'' treasure share=me'
        Add-Result 'waypoints' 'the private waypoint never reached Kurt''s game' ($leak -eq 0 -and [bool]$srvFull) "mentions in Kurt's log: $leak | $srvFull"
        $srvEdit = Get-Line 'wsrv' "^\[waypoints\] #\d+ edited waypoint #\d+ 'Clanlager 2'"
        $srvRef = Get-Line 'wsrv' '^\[waypoints\] #\d+ refused edit #\d+: Diesen Wegpunkt darf nur'
        Add-Result 'waypoints' 'the server applied the member''s edit and refused the outsider''s' ([bool]$srvEdit -and [bool]$srvRef) "$srvEdit | $srvRef"
    }
    [IO.File]::WriteAllText($wStop, 'stop')
    Wait-Exit 'wsrv' 90 | Out-Null
    if ($wReady) {
        $wWorld = Get-ChildItem "$RunDir\wsrv_saves" -Recurse -Directory -Filter 'World_*' -ErrorAction SilentlyContinue | Select-Object -First 1
        $wfile = if ($wWorld) { Join-Path $wWorld.FullName 'entities/waypoints.json' } else { '' }
        $wjson = if ($wfile -and (Test-Path $wfile)) { [IO.File]::ReadAllText($wfile) } else { '' }
        Add-Result 'waypoints' 'server saves the waypoints (entities/waypoints.json)' ([bool]($wjson -match 'Lager Nord' -and $wjson -match 'Geheimversteck' -and $wjson -match '"share":\s*3')) "$wfile"
    }
    Test-Errors 'waypoints' @('wsrv', 'wpa', 'wpb')
}

# ---------------------------------------------------------------- 0.39 demolish tool: marks of the clan, far buildings

# Hilda hosts, Gerd joins. Gerd marks three trees; Hilda sees the same marks, her workers fell them, the marks vanish for
# both. Hilda marks two, Gerd takes one back; the other one is saved with the host's world. Gerd clicks a campfire 14 m
# away: the tear-down starts at once and his hero does it.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'marks39') {
    $kport = Get-FreeUdpPort
    $setKA = Write-Settings 'mka' 'Hilda' 'a0000000000000000000000000000039'
    $setKB = Write-Settings 'mkb' 'Gerd' 'b0000000000000000000000000000039'
    Start-Game 'mka' @("--host=$kport", '--bind=127.0.0.1', '--world=MarkTest', '--seed=777', '--mp-test=mka', '--mp-time=560',
        "--saves=$RunDir\mka_saves", "--settings=$setKA") | Out-Null
    $kOpen = Wait-Line 'mka' '^\[mp\] host open' 120
    Add-Result 'marks39' 'Hilda opens her world' ([bool]("$kOpen" -match ': True')) "$kOpen"
    if ($kOpen -match ': True') {
        Start-Game 'mkb' @("--join=127.0.0.1:$kport", '--name=Gerd', '--mp-test=mkb', '--mp-time=540', "--saves=$RunDir\mkb_saves", "--settings=$setKB") | Out-Null
        Wait-Exit 'mkb' 640 | Out-Null
        Wait-Exit 'mka' 120 | Out-Null
        $checks = @(
            @('mkb', '^\[mp\] marks39: guest marked ', 'the guest marks three trees'),
            @('mka', '^\[mp\] marks39: host sees ', 'the host sees the guest''s marks'),
            @('mka', '^\[mp\] marks39: host: workers ', 'the workers fell every marked tree'),
            @('mkb', '^\[mp\] marks39: guest: workers ', 'the guest sees the workers on it and the marks vanish'),
            @('mkb', '^\[mp\] marks39: guest sees ', 'the guest sees the host''s marks and takes one back'),
            @('mka', '^\[mp\] marks39: host marked ', 'the host sees that mark go'),
            @('mkb', '^\[mp\] marks39: guest: far campfire ', 'a building 14 m away: the guest''s click starts it, his hero tears it down'),
            @('mka', '^\[mp\] marks39: host: campfire ', 'the host''s game removes it'),
            @('mkb', '^\[mp\] sites49: guest: wall ', '0.49: the guest''s wall from 40 m away: paid sites at once, the gap is named, undo'),
            @('mka', '^\[mp\] sites49: host: chest ', '0.49: the host gets all wood of the undone wall back'),
            @('mkb', '^\[mp\] sites49: guest: a piece ', '0.49: a piece on a tree marks it, cancelling ends that'),
            @('mka', '^\[mp\] sites49: host: site ', '0.49: the host sees the mark of the site come and go')
        )
        foreach ($c in $checks) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'marks39' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
        $kFile = Get-ChildItem "$RunDir\mka_saves" -Recurse -Filter 'clearmarks.json' -ErrorAction SilentlyContinue | Select-Object -First 1
        $kText = if ($kFile) { [IO.File]::ReadAllText($kFile.FullName) } else { '' }
        Add-Result 'marks39' 'the host saves the mark that is left (entities/clearmarks.json)' ([bool]($kText -match '"T:')) "$($kFile.FullName) $kText"
    }
    Test-Errors 'marks39' @('mka', 'mkb')
}

# ---------------------------------------------------------------- 0.42 signals of the clan, through a cave gate by standing

# Hanna hosts, Gustl joins (same clan). Gustl signals "Achtung, Gefahr!", Hanna gets it and answers "Hilfe!"; Gustl's
# burst of four is cut at three with a notice; the signals are gone after 8 s. Then Gustl walks into a cave mouth and
# stands (in), and stands in the exit (out); Hanna's authority counts both trips.
foreach ($pg in @(@('pings42', 'pga', 'pgb'), @('cavegate42', 'cga', 'cgb'))) {
    $pgKey = $pg[0]; $pgA = $pg[1]; $pgB = $pg[2]
    if ($script:OnlyKeys.Count -gt 0 -and $script:OnlyKeys -notcontains $pgKey) { continue }
    $gport = Get-FreeUdpPort
    $setGA = Write-Settings $pgA 'Hanna' 'a0000000000000000000000000000042'
    $setGB = Write-Settings $pgB 'Gustl' 'b0000000000000000000000000000042'
    Start-Game $pgA @("--host=$gport", '--bind=127.0.0.1', '--world=PingTest', '--seed=4242', "--mp-test=$pgA", '--mp-time=330',
        "--saves=$RunDir\$($pgA)_saves", "--settings=$setGA") | Out-Null
    $gOpen = Wait-Line $pgA '^\[mp\] host open' 120
    Add-Result $pgKey 'Hanna opens her world' ([bool]("$gOpen" -match ': True')) "$gOpen"
    if ($gOpen -match ': True') {
        Start-Game $pgB @("--join=127.0.0.1:$gport", '--name=Gustl', "--mp-test=$pgB", '--mp-time=300', "--saves=$RunDir\$($pgB)_saves", "--settings=$setGB") | Out-Null
        Wait-Exit $pgB 400 | Out-Null
        Wait-Exit $pgA 120 | Out-Null
        $checks = if ($pgKey -eq 'pings42') { @(
            @($pgA, '^\[mp\] pings42: host got ', 'the host gets the guest''s signal'),
            @($pgB, '^\[mp\] pings42: guest: own signal ', 'the guest gets his own and the host''s signal with a chat line'),
            @($pgB, '^\[mp\] pings42: guest: four at once', 'four at once: three go out, a notice for the fourth'),
            @($pgA, '^\[mp\] pings42: host: the guest''s burst', 'the host''s authority refuses the fourth'),
            @($pgB, '^\[mp\] pings42: guest: signals gone', 'the signals are gone after 8 s')
        ) } else { @(
            @($pgB, '^\[mp\] cavegate42: guest walked into ', 'the guest walks into a cave mouth and stands: inside, first person'),
            @($pgB, '^\[mp\] cavegate42: guest stood in the exit', 'standing in the exit takes him out'),
            @($pgA, '^\[mp\] cavegate42: host: ', 'the host''s authority counts both trips')
        ) }
        foreach ($c in $checks) {
            $l = Get-Line $c[0] $c[1]
            Add-Result $pgKey $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors $pgKey @($pgA, $pgB)
}

# ---------------------------------------------------------------- 0.43 combat: clan notices, towers at war, no raid offline

# Hanna hosts, Gustl joins, founds "Kampfbund" and declares war on her village (PvP on). Her alarm reaches only her; her
# manned tower shoots at a soldier of his clan; a raid announced on his clan warns him (with "Bedrohung") and does not
# come once he has left (GameAuthority.Combat43.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'combat43') {
    $c4port = Get-FreeUdpPort
    $setC4A = Write-Settings 'c4a' 'Hanna' 'a0000000000000000000000000000043'
    $setC4B = Write-Settings 'c4b' 'Gustl' 'b0000000000000000000000000000043'
    Start-Game 'c4a' @("--host=$c4port", '--bind=127.0.0.1', '--world=Combat43', '--seed=4343', '--mp-test=c4a', '--mp-time=330',
        "--saves=$RunDir\c4a_saves", "--settings=$setC4A") | Out-Null
    $c4Open = Wait-Line 'c4a' '^\[mp\] host open' 120
    Add-Result 'combat43' 'Hanna opens her world' ([bool]("$c4Open" -match ': True')) "$c4Open"
    if ($c4Open -match ': True') {
        Start-Game 'c4b' @("--join=127.0.0.1:$c4port", '--name=Gustl', '--mp-test=c4b', '--mp-time=300', "--saves=$RunDir\c4b_saves", "--settings=$setC4B") | Out-Null
        Wait-Exit 'c4b' 400 | Out-Null
        Wait-Exit 'c4a' 200 | Out-Null
        foreach ($c in @(
            @('c4a', '^\[mp\] combat43: host: war ', 'war declared; the alarm reaches the own clan'),
            @('c4a', '^\[mp\] combat43: host: tower ', 'a manned tower shoots at a soldier of the clan at war'),
            @('c4b', '^\[mp\] combat43: guest: ', 'the other clan''s alarm does not reach the guest; his raid warning shows the threat'),
            @('c4a', '^\[mp\] combat43: host: raid ', 'no raid on a clan while nobody of it is online'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'combat43' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'combat43' @('c4a', 'c4b')
}

# ---------------------------------------------------------------- 0.49 each clan finds its own caves

# Jana hosts, Jost joins and founds his own clan. He finds the farthest cave: his map shows it, hers does not; the save
# keeps it (MpCaves49.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'caves49') {
    $j9port = Get-FreeUdpPort
    $setJ9A = Write-Settings 'j9a' 'Jana' 'a0000000000000000000000000000149'
    $setJ9B = Write-Settings 'j9b' 'Jost' 'b0000000000000000000000000000149'
    Start-Game 'j9a' @("--host=$j9port", '--bind=127.0.0.1', '--world=Caves49', '--seed=4950', '--mp-test=j9a', '--mp-time=240',
        "--saves=$RunDir\j9a_saves", "--settings=$setJ9A") | Out-Null
    $j9Open = Wait-Line 'j9a' '^\[mp\] host open' 120
    Add-Result 'caves49' 'Jana opens her world' ([bool]("$j9Open" -match ': True')) "$j9Open"
    if ($j9Open -match ': True') {
        Start-Game 'j9b' @("--join=127.0.0.1:$j9port", '--name=Jost', '--mp-test=j9b', '--mp-time=220', "--saves=$RunDir\j9b_saves", "--settings=$setJ9B") | Out-Null
        Wait-Exit 'j9b' 300 | Out-Null
        Wait-Exit 'j9a' 200 | Out-Null
        foreach ($c in @(
            @('j9b', '^\[mp\] caves49: guest: own clan ', 'the new clan gets its own list with a hint'),
            @('j9b', '^\[mp\] caves49: guest: cave ', 'the guest finds a cave and is told'),
            @('j9a', '^\[mp\] caves49: host: the guest''s clan ', 'the clan of the host does not learn of it'),
            @('j9b', '^\[mp\] caves49: guest: chance ', 'soldiers of the guest clear a cave, he opens the chest'),
            @('j9a', '^\[mp\] caves49: host: the guest''s squad ', 'the squad stays secret, the chest is seen'),
            @('j9a', '^\[mp\] caves49: host: saved finds ', 'the save keeps who found what'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'caves49' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'caves49' @('j9a', 'j9b')
}

# ---------------------------------------------------------------- 0.49 dodge roll, raid banner, fair defeat

# Hanna hosts, Gustl joins her village. His dodge roll is seen by her and accepted by the server; the raid banner counts
# for both; a wolf defeats him: the killer is named and his goods are marked for him only (MpCombat49.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'combat49') {
    $k9port = Get-FreeUdpPort
    $setK9A = Write-Settings 'k9a' 'Hanna' 'a0000000000000000000000000000049'
    $setK9B = Write-Settings 'k9b' 'Gustl' 'b0000000000000000000000000000049'
    Start-Game 'k9a' @("--host=$k9port", '--bind=127.0.0.1', '--world=Combat49', '--seed=4949', '--mp-test=k9a', '--mp-time=300',
        "--saves=$RunDir\k9a_saves", "--settings=$setK9A") | Out-Null
    $k9Open = Wait-Line 'k9a' '^\[mp\] host open' 120
    Add-Result 'combat49' 'Hanna opens her world' ([bool]("$k9Open" -match ': True')) "$k9Open"
    if ($k9Open -match ': True') {
        Start-Game 'k9b' @("--join=127.0.0.1:$k9port", '--name=Gustl', '--mp-test=k9b', '--mp-time=280', "--saves=$RunDir\k9b_saves", "--settings=$setK9B") | Out-Null
        Wait-Exit 'k9b' 380 | Out-Null
        Wait-Exit 'k9a' 200 | Out-Null
        foreach ($c in @(
            @('k9b', '^\[mp\] combat49: guest: roll ', 'the guest rolls aside'),
            @('k9a', '^\[mp\] combat49: host: guest''s roll ', 'the host sees the roll, the server accepts the way'),
            @('k9a', '^\[mp\] combat49: host: raid ', 'the raid banner counts the attackers (host)'),
            @('k9b', '^\[mp\] combat49: guest: raid ', 'the raid banner counts the attackers (guest)'),
            @('k9b', '^\[mp\] combat49: guest: defeated ', 'the killer is named, the goods are marked for the guest'),
            @('k9a', '^\[mp\] combat49: host: guest defeated ', 'the goods lie there, no marker for the host'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'combat49' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'combat49' @('k9a', 'k9b')
}

# ---------------------------------------------------------------- 0.49 economy and balance

# Hanna hosts, Gustl joins her village. His research and his advance run side by side for both; the raid the wonder draws is
# announced to both; the finished wonder rewards both profiles (MpBalance49.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'balance49') {
    $b49port = Get-FreeUdpPort
    $setB49A = Write-Settings 'k49a' 'Hanna' 'a0000000000000000000000000000149'
    $setB49B = Write-Settings 'k49b' 'Gustl' 'b0000000000000000000000000000149'
    Start-Game 'k49a' @("--host=$b49port", '--bind=127.0.0.1', '--world=Balance49', '--seed=4950', '--mp-test=k49a', '--mp-time=240',
        "--saves=$RunDir\k49a_saves", "--settings=$setB49A") | Out-Null
    $b49Open = Wait-Line 'k49a' '^\[mp\] host open' 120
    Add-Result 'balance49' 'Hanna opens her world' ([bool]("$b49Open" -match ': True')) "$b49Open"
    if ($b49Open -match ': True') {
        Start-Game 'k49b' @("--join=127.0.0.1:$b49port", '--name=Gustl', '--mp-test=k49b', '--mp-time=220', "--saves=$RunDir\k49b_saves", "--settings=$setB49B") | Out-Null
        Wait-Exit 'k49b' 320 | Out-Null
        Wait-Exit 'k49a' 200 | Out-Null
        foreach ($c in @(
            @('k49a', '^\[mp\] balance49: host: the guest''s research ', 'research and advance grow side by side (host)'),
            @('k49b', '^\[mp\] balance49: guest: research ', 'both run at once for the guest'),
            @('k49a', '^\[mp\] balance49: host: raid ', 'the raid of the wonder is announced (host)'),
            @('k49b', '^\[mp\] balance49: guest: raid ', 'the raid of the wonder is announced (guest)'),
            @('k49a', '^\[mp\] balance49: host: finished', 'the wonder rewards the host'),
            @('k49b', '^\[mp\] balance49: guest: the wonder ', 'the wonder rewards the guest'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'balance49' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'balance49' @('k49a', 'k49b')
}

# ---------------------------------------------------------------- 0.44 soldiers ordered against a foreign hero

# Hanna hosts, Gustl joins and founds "Heldenjagd". Her two Krieger 20 m from his hero are ordered against him: refused
# without a war; after she declares war they walk there and he takes damage (GameAuthority.HeroAttack44.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'heroattack44') {
    $h4port = Get-FreeUdpPort
    $setH4A = Write-Settings 'h4a' 'Hanna' 'a0000000000000000000000000000044'
    $setH4B = Write-Settings 'h4b' 'Gustl' 'b0000000000000000000000000000044'
    Start-Game 'h4a' @("--host=$h4port", '--bind=127.0.0.1', '--world=HeroAttack44', '--seed=4444', '--mp-test=h4a', '--mp-time=300',
        "--saves=$RunDir\h4a_saves", "--settings=$setH4A") | Out-Null
    $h4Open = Wait-Line 'h4a' '^\[mp\] host open' 120
    Add-Result 'heroattack44' 'Hanna opens her world' ([bool]("$h4Open" -match ': True')) "$h4Open"
    if ($h4Open -match ': True') {
        Start-Game 'h4b' @("--join=127.0.0.1:$h4port", '--name=Gustl', '--mp-test=h4b', '--mp-time=280', "--saves=$RunDir\h4b_saves", "--settings=$setH4B") | Out-Null
        Wait-Exit 'h4b' 380 | Out-Null
        Wait-Exit 'h4a' 200 | Out-Null
        foreach ($c in @(
            @('h4a', '^\[mp\] heroattack44: host: guest clan ', 'without a war the order on the hero is refused'),
            @('h4a', '^\[mp\] heroattack44: host: war ', 'at war the Krieger take the order and strike the hero'),
            @('h4b', '^\[mp\] heroattack44: guest: ', 'the guest sees his hero hurt'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'heroattack44' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'heroattack44' @('h4a', 'h4b')
}

# ---------------------------------------------------------------- 0.45 the hero as leader

# Hanna hosts, Gustl joins (same clan): he sees her "Sammeln!" over her hero. He founds "Andere": her aura and her next order
# reach only her own Krieger, he hears nothing; his own order reaches his own (GameAuthority.HeroLeader45.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'leader45') {
    $l5port = Get-FreeUdpPort
    $setL5A = Write-Settings 'l5a' 'Hanna' 'a0000000000000000000000000004505'
    $setL5B = Write-Settings 'l5b' 'Gustl' 'b0000000000000000000000000004505'
    Start-Game 'l5a' @("--host=$l5port", '--bind=127.0.0.1', '--world=Leader45', '--seed=4545', '--mp-test=l5a', '--mp-time=300',
        "--saves=$RunDir\l5a_saves", "--settings=$setL5A") | Out-Null
    $l5Open = Wait-Line 'l5a' '^\[mp\] host open' 120
    Add-Result 'leader45' 'Hanna opens her world' ([bool]("$l5Open" -match ': True')) "$l5Open"
    if ($l5Open -match ': True') {
        Start-Game 'l5b' @("--join=127.0.0.1:$l5port", '--name=Gustl', '--mp-test=l5b', '--mp-time=280', "--saves=$RunDir\l5b_saves", "--settings=$setL5B") | Out-Null
        Wait-Exit 'l5b' 380 | Out-Null
        Wait-Exit 'l5a' 200 | Out-Null
        foreach ($c in @(
            @('l5a', '^\[mp\] leader45: host: same clan ', 'her Krieger obeys "Sammeln!"'),
            @('l5b', '^\[mp\] leader45: guest: clan mate', 'the clan mate sees the order and the ring over her hero'),
            @('l5a', '^\[mp\] leader45: host: guest clan ', 'another clan''s Krieger beside her gets neither aura nor order'),
            @('l5a', '^\[mp\] leader45: host: guest seen ', 'his own order reaches his own Krieger'),
            @('l5b', '^\[mp\] leader45: guest: own clan ', 'the other clan hears none of her orders; his own shows with its cooldown'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'leader45' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'leader45' @('l5a', 'l5b')
}

# ---------------------------------------------------------------- 0.46 the wonder

# Hanna builds the Weltenuhr section by section; Gustl (clan "Nachbarn") hears of its beginning and end, sees it grow and
# the celebration; Mia joins Hanna's clan afterwards and opens the statistics (GameAuthority.Wonder46.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'wonder46') {
    $w6port = Get-FreeUdpPort
    $setW6A = Write-Settings 'w6a' 'Hanna' 'a0000000000000000000000000004646'
    $setW6B = Write-Settings 'w6b' 'Gustl' 'b0000000000000000000000000004646'
    $setW6C = Write-Settings 'w6c' 'Mia' 'c0000000000000000000000000004646'
    Start-Game 'w6a' @("--host=$w6port", '--bind=127.0.0.1', '--world=Wunder46', '--seed=4646', '--mp-test=w6a', '--mp-time=300',
        "--saves=$RunDir\w6a_saves", "--settings=$setW6A") | Out-Null
    $w6Open = Wait-Line 'w6a' '^\[mp\] host open' 120
    Add-Result 'wonder46' 'Hanna opens her world' ([bool]("$w6Open" -match ': True')) "$w6Open"
    if ($w6Open -match ': True') {
        Start-Game 'w6b' @("--join=127.0.0.1:$w6port", '--name=Gustl', '--mp-test=w6b', '--mp-time=240', "--saves=$RunDir\w6b_saves", "--settings=$setW6B") | Out-Null
        Wait-Line 'w6a' '^\[mp\] wonder46: host: ' 200 | Out-Null
        Start-Game 'w6c' @("--join=127.0.0.1:$w6port", '--name=Mia', '--mp-test=w6c', '--mp-time=120', "--saves=$RunDir\w6c_saves", "--settings=$setW6C") | Out-Null
        Wait-Exit 'w6b' 260 | Out-Null
        Wait-Exit 'w6c' 160 | Out-Null
        Wait-Exit 'w6a' 120 | Out-Null
        foreach ($c in @(
            @('w6a', '^\[mp\] wonder46: host: ', 'all sections, then the closing window'),
            @('w6b', '^\[mp\] wonder46: guest: ', 'another clan hears of beginning and end, sees every section and the celebration'),
            @('w6c', '^\[mp\] wonder46: late: ', 'a clan mate who joins later sees it finished and opens the statistics'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'wonder46' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'wonder46' @('w6a', 'w6b', 'w6c')
}

# ---------------------------------------------------------------- 0.45 Katapult and Burg

# Hanna hosts, Gustl joins and founds "Burgfeind". Her Katapult throws at his tower: nothing in peace, at war he sees the
# stone fly and then the damage; a second Burg of her clan is refused (GameAuthority.Siege45.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'castle45') {
    $c5port = Get-FreeUdpPort
    $setC5A = Write-Settings 'c5a' 'Hanna' 'a0000000000000000000000000004545'
    $setC5B = Write-Settings 'c5b' 'Gustl' 'b0000000000000000000000000004545'
    Start-Game 'c5a' @("--host=$c5port", '--bind=127.0.0.1', '--world=Castle45', '--seed=4545', '--mp-test=c5a', '--mp-time=300',
        "--saves=$RunDir\c5a_saves", "--settings=$setC5A") | Out-Null
    $c5Open = Wait-Line 'c5a' '^\[mp\] host open' 120
    Add-Result 'castle45' 'Hanna opens her world' ([bool]("$c5Open" -match ': True')) "$c5Open"
    if ($c5Open -match ': True') {
        Start-Game 'c5b' @("--join=127.0.0.1:$c5port", '--name=Gustl', '--mp-test=c5b', '--mp-time=280', "--saves=$RunDir\c5b_saves", "--settings=$setC5B") | Out-Null
        Wait-Exit 'c5b' 380 | Out-Null
        Wait-Exit 'c5a' 200 | Out-Null
        foreach ($c in @(
            @('c5a', '^\[mp\] castle45: host: guest clan ', 'her Katapult hits his tower only at war'),
            @('c5b', '^\[mp\] castle45: guest: own clan ', 'the second player sees the stone fly, then the damage of his tower'),
            @('c5a', '^\[mp\] castle45: host: second Burg ', 'a second Burg of the clan is refused'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'castle45' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'castle45' @('c5a', 'c5b')
}

# ---------------------------------------------------------------- 0.46 late military

# Hanna hosts, Gustl joins and founds "Blitzfeind". Her Teslaturm and Kanonenturm leave his drone alone in peace; at war he
# sees flash and ball and his drone falls (GameAuthority.LateMilitary46.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'military46') {
    $m6port = Get-FreeUdpPort
    $setM6A = Write-Settings 'm6a' 'Hanna' 'a0000000000000000000000000004646'
    $setM6B = Write-Settings 'm6b' 'Gustl' 'b0000000000000000000000000004646'
    Start-Game 'm6a' @("--host=$m6port", '--bind=127.0.0.1', '--world=Militaer46', '--seed=4545', '--mp-test=m6a', '--mp-time=300',
        "--saves=$RunDir\m6a_saves", "--settings=$setM6A") | Out-Null
    $m6Open = Wait-Line 'm6a' '^\[mp\] host open' 120
    Add-Result 'military46' 'Hanna opens her world' ([bool]("$m6Open" -match ': True')) "$m6Open"
    if ($m6Open -match ': True') {
        Start-Game 'm6b' @("--join=127.0.0.1:$m6port", '--name=Gustl', '--mp-test=m6b', '--mp-time=280', "--saves=$RunDir\m6b_saves", "--settings=$setM6B") | Out-Null
        Wait-Exit 'm6b' 380 | Out-Null
        Wait-Exit 'm6a' 200 | Out-Null
        foreach ($c in @(
            @('m6a', '^\[mp\] military46: host: guest clan ', 'her towers shoot his drone only at war'),
            @('m6b', '^\[mp\] military46: guest: own clan ', 'the second player sees drone, flash, glow and ball'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'military46' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'military46' @('m6a', 'm6b')
}

# ---------------------------------------------------------------- 0.46 drones

# Hanna hosts two Drohnenhäfen, one of her clan, one of another: Gustl sees the drones of both fly with their loads; each clan's
# drones serve only their own mill (DronesEvent, DroneFleet.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'drones46') {
    $dr6port = Get-FreeUdpPort
    $setDr6A = Write-Settings 'dr6a' 'Hanna' 'a0000000000000000000000000000146'
    $setDr6B = Write-Settings 'dr6b' 'Gustl' 'b0000000000000000000000000000146'
    Start-Game 'dr6a' @("--host=$dr6port", '--bind=127.0.0.1', '--world=Drones46', '--seed=4545', '--mp-test=dr6a', '--mp-time=220',
        "--saves=$RunDir\dr6a_saves", "--settings=$setDr6A") | Out-Null
    $dr6Open = Wait-Line 'dr6a' '^\[mp\] host open' 120
    Add-Result 'drones46' 'Hanna opens her world' ([bool]("$dr6Open" -match ': True')) "$dr6Open"
    if ($dr6Open -match ': True') {
        Start-Game 'dr6b' @("--join=127.0.0.1:$dr6port", '--name=Gustl', '--mp-test=dr6b', '--mp-time=200', "--saves=$RunDir\dr6b_saves", "--settings=$setDr6B") | Out-Null
        Wait-Exit 'dr6b' 280 | Out-Null
        Wait-Exit 'dr6a' 120 | Out-Null
        $dr6Host = Get-Line 'dr6a' '^\[mp\] drones46: host: '
        Add-Result 'drones46' 'each clan''s drones serve only their own mill' ([bool]("$dr6Host" -match 'ok=True')) "$dr6Host"
        $dr6Guest = Get-Line 'dr6b' '^\[mp\] drones46: guest: '
        Add-Result 'drones46' 'Gustl sees the drones of both clans fly' ([bool]("$dr6Guest" -match 'ok=True')) "$dr6Guest"
    }
    Test-Errors 'drones46' @('dr6a', 'dr6b')
}

# ---------------------------------------------------------------- 0.46 Bohrturm

# Hanna hosts (Dampfzeit, Bodenkunde), Gustl of the same clan places a drill where his preview says what lies there; her gnomes
# work it, he sees it turn and the yield in its store (GameAuthority.Drill46.cs, OreSeenEvent).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'drill46') {
    $d6port = Get-FreeUdpPort
    $setD6A = Write-Settings 'd6a' 'Hanna' 'a0000000000000000000000000000046'
    $setD6B = Write-Settings 'd6b' 'Gustl' 'b0000000000000000000000000000046'
    Start-Game 'd6a' @("--host=$d6port", '--bind=127.0.0.1', '--world=Drill46', '--seed=4545', '--mp-test=d6a', '--mp-time=220',
        "--saves=$RunDir\d6a_saves", "--settings=$setD6A") | Out-Null
    $d6Open = Wait-Line 'd6a' '^\[mp\] host open' 120
    Add-Result 'drill46' 'Hanna opens her world' ([bool]("$d6Open" -match ': True')) "$d6Open"
    if ($d6Open -match ': True') {
        Start-Game 'd6b' @("--join=127.0.0.1:$d6port", '--name=Gustl', '--mp-test=d6b', '--mp-time=200', "--saves=$RunDir\d6b_saves", "--settings=$setD6B") | Out-Null
        Wait-Exit 'd6b' 280 | Out-Null
        Wait-Exit 'd6a' 120 | Out-Null
        $d6Host = Get-Line 'd6a' '^\[mp\] drill46: host: '
        Add-Result 'drill46' 'the guest''s drill stands and digs what lies there' ([bool]("$d6Host" -match 'ok=True')) "$d6Host"
        $d6Guest = Get-Line 'd6b' '^\[mp\] drill46: guest: '
        Add-Result 'drill46' 'Gustl knows the clan''s explored area, his preview is right, he sees the drill work' ([bool]("$d6Guest" -match 'ok=True')) "$d6Guest"
    }
    Test-Errors 'drill46' @('d6a', 'd6b')
}

# ---------------------------------------------------------------- 0.45 ore map per clan

# Hanna hosts, Gustl joins and founds "Erzsucher". Her hero visits a gold deposit 300 m away; her map gets it. Gustl
# prints every deposit the server ever sent him: Hanna's must not be among them (GameAuthority.OreMap45.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'oremap45') {
    $o5port = Get-FreeUdpPort
    $setO5A = Write-Settings 'o5a' 'Hanna' 'a0000000000000000000000000000045'
    $setO5B = Write-Settings 'o5b' 'Gustl' 'b0000000000000000000000000000045'
    Start-Game 'o5a' @("--host=$o5port", '--bind=127.0.0.1', '--world=OreMap45', '--seed=4545', '--mp-test=o5a', '--mp-time=200',
        "--saves=$RunDir\o5a_saves", "--settings=$setO5A") | Out-Null
    $o5Open = Wait-Line 'o5a' '^\[mp\] host open' 120
    Add-Result 'oremap45' 'Hanna opens her world' ([bool]("$o5Open" -match ': True')) "$o5Open"
    if ($o5Open -match ': True') {
        Start-Game 'o5b' @("--join=127.0.0.1:$o5port", '--name=Gustl', '--mp-test=o5b', '--mp-time=180', "--saves=$RunDir\o5b_saves", "--settings=$setO5B") | Out-Null
        Wait-Exit 'o5b' 260 | Out-Null
        Wait-Exit 'o5a' 120 | Out-Null
        $o5Host = Get-Line 'o5a' '^\[mp\] oremap45: host: '
        Add-Result 'oremap45' 'Hanna explores a gold deposit; it is on her map, not in the other clan''s list' ([bool]("$o5Host" -match 'ok=True')) "$o5Host"
        $o5Guest = Get-Line 'o5b' '^\[mp\] oremap45: guest: '
        Add-Result 'oremap45' 'Gustl founds his own clan and gets his ore map' ([bool]("$o5Guest" -match 'ok=True')) "$o5Guest"
        $o5Spot = if ("$o5Host" -match 'gold at (-?[\d.]+,-?[\d.]+) ') { $Matches[1] } else { '' }
        $o5Spots = if ("$o5Guest" -match 'spots=(\S*)') { @($Matches[1] -split ';') } else { @('?') }
        Add-Result 'oremap45' 'Gustl never receives the deposit only Hanna''s clan explored' ([bool]($o5Spot -and $o5Spots -notcontains $o5Spot -and $o5Spots -notcontains '?')) "spot $o5Spot; Gustl got $($o5Spots.Count) spots"
    }
    Test-Errors 'oremap45' @('o5a', 'o5b')
}

# ---------------------------------------------------------------- 0.45 handcarts

# Hanna's carriers take two handcarts out of the stock; Gustl (same clan) sees both on the carriers and the right stock.
# Without carriers the carts lie in the stock again (GameAuthority.Carts45.cs, TourHandcart45.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'handcart45') {
    $hc5port = Get-FreeUdpPort
    $setHc5A = Write-Settings 'hc5a' 'Hanna' 'a0000000000000000000000000000046'
    $setHc5B = Write-Settings 'hc5b' 'Gustl' 'b0000000000000000000000000000046'
    Start-Game 'hc5a' @("--host=$hc5port", '--bind=127.0.0.1', '--world=Handkarren45', '--seed=4546', '--mp-test=hc5a', '--mp-time=240',
        "--saves=$RunDir\hc5a_saves", "--settings=$setHc5A") | Out-Null
    $hc5Open = Wait-Line 'hc5a' '^\[mp\] host open' 120
    Add-Result 'handcart45' 'Hanna opens her world' ([bool]("$hc5Open" -match ': True')) "$hc5Open"
    if ($hc5Open -match ': True') {
        Start-Game 'hc5b' @("--join=127.0.0.1:$hc5port", '--name=Gustl', '--mp-test=hc5b', '--mp-time=220', "--saves=$RunDir\hc5b_saves", "--settings=$setHc5B") | Out-Null
        Wait-Exit 'hc5b' 280 | Out-Null
        Wait-Exit 'hc5a' 120 | Out-Null
        foreach ($c in @(
            @('hc5a', '^\[mp\] handcart45: host carts', 'two carriers take the two carts out of the stock'),
            @('hc5b', '^\[mp\] handcart45: guest sees', 'the guest sees both carts on the carriers, none in the stock'),
            @('hc5a', '^\[mp\] handcart45: host without', 'without carriers both are back, none lost or doubled'),
            @('hc5b', '^\[mp\] handcart45: guest after', 'the guest sees the stock with two carts again'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'handcart45' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'handcart45' @('hc5a', 'hc5b')
}

# ---------------------------------------------------------------- 0.45 housing

# Gustl (same clan) orders the upgrade of Hanna's house and sees level 2 (places, look), the needs of the Langhaus turn
# green with a well, and the worker rested after the night (GameAuthority.Housing45.cs, TourHousing45.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'housing45') {
    $ho5port = Get-FreeUdpPort
    $setHo5A = Write-Settings 'ho5a' 'Hanna' 'a0000000000000000000000000000047'
    $setHo5B = Write-Settings 'ho5b' 'Gustl' 'b0000000000000000000000000000047'
    Start-Game 'ho5a' @("--host=$ho5port", '--bind=127.0.0.1', '--world=Wohnen45', '--seed=4547', '--mp-test=ho5a', '--mp-time=300',
        "--saves=$RunDir\ho5a_saves", "--settings=$setHo5A") | Out-Null
    $ho5Open = Wait-Line 'ho5a' '^\[mp\] host open' 120
    Add-Result 'housing45' 'Hanna opens her world' ([bool]("$ho5Open" -match ': True')) "$ho5Open"
    if ($ho5Open -match ': True') {
        Start-Game 'ho5b' @("--join=127.0.0.1:$ho5port", '--name=Gustl', '--mp-test=ho5b', '--mp-time=280', "--saves=$RunDir\ho5b_saves", "--settings=$setHo5B") | Out-Null
        Wait-Exit 'ho5b' 320 | Out-Null
        Wait-Exit 'ho5a' 120 | Out-Null
        foreach ($c in @(
            @('ho5a', '^\[mp\] housing45: host upgrade', 'the guest orders the upgrade of the host''s house, level 2'),
            @('ho5b', '^\[mp\] housing45: guest upgrade', 'the guest sees 7 places, the capacity and the new look'),
            @('ho5b', '^\[mp\] housing45: guest needs', 'the needs of the Langhaus are met once the well stands'),
            @('ho5a', '^\[mp\] housing45: host worker', 'a worker sleeps the night in a house and is rested'),
            @('ho5b', '^\[mp\] housing45: guest sees', 'the guest sees the house bonus of the worker'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'housing45' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'housing45' @('ho5a', 'ho5b')
}

# ---------------------------------------------------------------- 0.46 late dwellings

# Gustl orders level 2 of Hanna's Mietshaus and sees places and look, the need for electricity turns green with a net, a
# worker sleeps there, one far away rests where he is (GameAuthority.Sleep.cs, TourHousing46.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'housing46') {
    $ho6port = Get-FreeUdpPort
    $setHo6A = Write-Settings 'ho6a' 'Hanna' 'a0000000000000000000000000000146'
    $setHo6B = Write-Settings 'ho6b' 'Gustl' 'b0000000000000000000000000000146'
    Start-Game 'ho6a' @("--host=$ho6port", '--bind=127.0.0.1', '--world=Wohnen46', '--seed=4646', '--mp-test=ho6a', '--mp-time=300',
        "--saves=$RunDir\ho6a_saves", "--settings=$setHo6A") | Out-Null
    $ho6Open = Wait-Line 'ho6a' '^\[mp\] host open' 120
    Add-Result 'housing46' 'Hanna opens her world' ([bool]("$ho6Open" -match ': True')) "$ho6Open"
    if ($ho6Open -match ': True') {
        Start-Game 'ho6b' @("--join=127.0.0.1:$ho6port", '--name=Gustl', '--mp-test=ho6b', '--mp-time=280', "--saves=$RunDir\ho6b_saves", "--settings=$setHo6B") | Out-Null
        Wait-Exit 'ho6b' 320 | Out-Null
        Wait-Exit 'ho6a' 120 | Out-Null
        foreach ($c in @(
            @('ho6a', '^\[mp\] housing46: host upgrade', 'the guest orders the upgrade of the host''s house, level 2'),
            @('ho6b', '^\[mp\] housing46: guest upgrade', 'the guest sees 40 places, the capacity and the new look'),
            @('ho6b', '^\[mp\] housing46: guest needs', 'the need for electricity is met once the house is on the net'),
            @('ho6a', '^\[mp\] housing46: host worker', 'a worker sleeps in the Mietshaus and is rested, one 300 m away rests where he is'),
            @('ho6b', '^\[mp\] housing46: guest sees', 'the guest sees the house bonus of the worker'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'housing46' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'housing46' @('ho6a', 'ho6b')
}

# ---------------------------------------------------------------- 0.49 windows

# Gustl puts his things into Hanna's chest with one button (his bread stays with him), takes all back and deposits the rest
# in the stockpile (GameAuthority.Storage49.cs, HeroKeep49.cs, TourWindows49.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'windows49') {
    $w49port = Get-FreeUdpPort
    $setW49A = Write-Settings 'w49a' 'Hanna' 'a0000000000000000000000000000149'
    $setW49B = Write-Settings 'w49b' 'Gustl' 'b0000000000000000000000000000149'
    Start-Game 'w49a' @("--host=$w49port", '--bind=127.0.0.1', '--world=Fenster49', '--seed=4949', '--mp-test=w49a', '--mp-time=240',
        "--saves=$RunDir\w49a_saves", "--settings=$setW49A") | Out-Null
    $w49Open = Wait-Line 'w49a' '^\[mp\] host open' 120
    Add-Result 'windows49' 'Hanna opens her world' ([bool]("$w49Open" -match ': True')) "$w49Open"
    if ($w49Open -match ': True') {
        Start-Game 'w49b' @("--join=127.0.0.1:$w49port", '--name=Gustl', '--mp-test=w49b', '--mp-time=220', "--saves=$RunDir\w49b_saves", "--settings=$setW49B") | Out-Null
        Wait-Exit 'w49b' 260 | Out-Null
        Wait-Exit 'w49a' 120 | Out-Null
        foreach ($c in @(
            @('w49b', '^\[mp\] windows49: guest chest', 'the guest puts all in and takes all out with one button each, his bread stays'),
            @('w49a', '^\[mp\] windows49: host sees the guest', 'the host sees the things in the chest'),
            @('w49a', '^\[mp\] windows49: host sees the chest', 'the host sees the chest emptied'),
            @('w49b', '^\[mp\] windows49: guest deposit', 'the guest deposits everything but his bread'),
            @('w49a', '^\[mp\] windows49: host stockpile', 'the host sees the deposit, the bread stayed'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'windows49' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'windows49' @('w49a', 'w49b')
}

# ---------------------------------------------------------------- 0.49 order queue and stop

# Gustl sends two of the clan's workers along three spots (Shift + right click) and stops them on a second plan; the
# host's authority walks and stops them (GameAuthority.OrderQueue49.cs, TourUnits49.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'units49') {
    $u9port = Get-FreeUdpPort
    $setU9A = Write-Settings 'u9a' 'Hanna' 'a0000000000000000000000000000149'
    $setU9B = Write-Settings 'u9b' 'Gustl' 'b0000000000000000000000000000149'
    Start-Game 'u9a' @("--host=$u9port", '--bind=127.0.0.1', '--world=Befehle49', '--seed=4646', '--mp-test=u9a', '--mp-time=300',
        "--saves=$RunDir\u9a_saves", "--settings=$setU9A") | Out-Null
    $u9Open = Wait-Line 'u9a' '^\[mp\] host open' 120
    Add-Result 'units49' 'Hanna opens her world' ([bool]("$u9Open" -match ': True')) "$u9Open"
    if ($u9Open -match ': True') {
        Start-Game 'u9b' @("--join=127.0.0.1:$u9port", '--name=Gustl', '--mp-test=u9b', '--mp-time=280', "--saves=$RunDir\u9b_saves", "--settings=$setU9B") | Out-Null
        Wait-Exit 'u9b' 320 | Out-Null
        Wait-Exit 'u9a' 120 | Out-Null
        foreach ($c in @(
            @('u9b', '^\[mp\] units49: guest sees', 'the guest sees the planned spots and the workers walk them'),
            @('u9a', '^\[mp\] units49: host walks', 'the host walks the guest''s spots one after the other'),
            @('u9b', '^\[mp\] units49: guest stops', 'the guest''s "Stopp" ends order and plan'),
            @('u9a', '^\[mp\] units49: host second', 'on the host they stop on the way'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'units49' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'units49' @('u9a', 'u9b')
}

# ---------------------------------------------------------------- 0.52 the hero's crossbow

# Gustl makes a crossbow after the research and shoots an ironclad, asking for shots far too often; Hanna sees the crossbow in
# his hands, being spanned, and the bolts; the clan's own crossbows stay in the store (TourCrossbow52.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'crossbow52') {
    $x5port = Get-FreeUdpPort
    $setX5A = Write-Settings 'x52a' 'Hanna' 'a0000000000000000000000000000152'
    $setX5B = Write-Settings 'x52b' 'Gustl' 'b0000000000000000000000000000152'
    Start-Game 'x52a' @("--host=$x5port", '--bind=127.0.0.1', '--world=Armbrust52', '--seed=4646', '--mp-test=x52a', '--mp-time=300',
        "--saves=$RunDir\x52a_saves", "--settings=$setX5A") | Out-Null
    $x5Open = Wait-Line 'x52a' '^\[mp\] host open' 120
    Add-Result 'crossbow52' 'Hanna opens her world' ([bool]("$x5Open" -match ': True')) "$x5Open"
    if ($x5Open -match ': True') {
        Start-Game 'x52b' @("--join=127.0.0.1:$x5port", '--name=Gustl', '--mp-test=x52b', '--mp-time=280', "--saves=$RunDir\x52b_saves", "--settings=$setX5B") | Out-Null
        Wait-Exit 'x52b' 320 | Out-Null
        Wait-Exit 'x52a' 120 | Out-Null
        foreach ($c in @(
            @('x52b', '^\[mp\] crossbow52: guest locked', 'the guest makes a crossbow only after the research and takes it in his hand'),
            @('x52b', '^\[mp\] crossbow52: guest shoots', 'the guest shoots an ironclad, one arrow per shot'),
            @('x52a', '^\[mp\] crossbow52: host sees', 'the host sees the crossbow in his hands being spanned'),
            @('x52a', '^\[mp\] crossbow52: host counts', 'asking more often is no faster; the store keeps its crossbows'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'crossbow52' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'crossbow52' @('x52a', 'x52b')
}

# ---------------------------------------------------------------- 0.49 guests, members, connections

# Hanna lets Gustl in at the door; as a guest he tears nothing down, as a member he does. He founds a clan and gives it up
# after a question with numbers, sees the silence of the host, finds his hero at another port and comes back by himself
# after a restart. A second machine named Gustl gets the hero back with "/identity" (TourNet49.cs, MainReconnect49.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'rights49') {
    $r9port = Get-FreeUdpPort
    $setR9A = Write-Settings 'r9a' 'Hanna' 'a0000000000000000000000000000149'
    $setR9B = Write-Settings 'r9b' 'Gustl' 'b0000000000000000000000000000149'
    $setR9C = Write-Settings 'r9c' 'Gustl' 'c0000000000000000000000000000149'
    New-Item -ItemType Directory -Force "$RunDir\r9a_config" | Out-Null # his own server.json: guests must ask here only
    Start-Game 'r9a' @("--host=$r9port", "--config=$RunDir\r9a_config\server.json", '--bind=127.0.0.1', '--world=Rechte49', '--seed=4747', '--mp-test=r9a', '--mp-time=600',
        '--new-players=guests', '--access=ask', "--saves=$RunDir\r9a_saves", "--settings=$setR9A") | Out-Null
    $r9Open = Wait-Line 'r9a' '^\[mp\] host open' 120
    Add-Result 'rights49' 'Hanna opens her world' ([bool]("$r9Open" -match ': True')) "$r9Open"
    if ($r9Open -match ': True') {
        Start-Game 'r9b' @("--join=127.0.0.1:$r9port", '--name=Gustl', '--mp-test=r9b', '--mp-time=420', '--reconnect', "--saves=$RunDir\r9b_saves", "--settings=$setR9B") | Out-Null
        Wait-Exit 'r9b' 480 | Out-Null
        $r9next = $r9port + 1
        Start-Game 'r9c' @("--join=127.0.0.1:$r9next", '--name=Gustl', '--mp-test=r9c', '--mp-time=200', '--reconnect', "--saves=$RunDir\r9c_saves", "--settings=$setR9C") | Out-Null
        Wait-Exit 'r9c' 240 | Out-Null
        Wait-Exit 'r9a' 120 | Out-Null
        foreach ($c in @(
            @('r9a', '^\[mp\] rights49: host lets', 'the host lets the waiting player in'),
            @('r9b', '^\[mp\] rights49: guest may not', 'a guest tears nothing down and reads why'),
            @('r9b', '^\[mp\] rights49: guest is a member', 'taken in he may'),
            @('r9a', '^\[mp\] rights49: host: guest changed', 'the chat tells the host who tears down what'),
            @('r9a', '^\[mp\] rights49: host reads', 'clan chat and whisper arrive'),
            @('r9b', '^\[mp\] rights49: guest: clan', 'giving up the own clan asks first, with numbers'),
            @('r9a', '^\[mp\] rights49: host: own clan', 'the village has him back'),
            @('r9b', '^\[mp\] rights49: guest: silence', 'a silent host shows the banner'),
            @('r9b', "^\[mp\] rights49: guest: 'Die Welt", 'the host closed the world: own title, no tries'),
            @('r9b', '^\[mp\] rights49: guest at the new address', 'another port: the same hero, still a member'),
            @('r9a', '^\[mp\] rights49: host at another port', 'the host knows him without a question'),
            @('r9b', "^\[mp\] rights49: guest: 'Der Server", 'after a restart he comes back by himself'),
            @('r9a', '^\[mp\] rights49: host after the restart', 'the host sees him again'),
            @('r9c', "^\[mp\] rights49: other machine: 'Dieser", 'the same name on another machine: the server says so'),
            @('r9a', '^\[mp\] rights49: host: another machine', '"/identity" gives the hero back'),
            @('r9c', "^\[mp\] rights49: other machine: 'Einmal", 'he logs in again by himself as his earlier hero'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'rights49' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'rights49' @('r9a', 'r9b', 'r9c')
}

# ---------------------------------------------------------------- 0.44 game speed

# Hanna hosts alone and sets 3×; when Gustl joins the world runs at 1× and 2× is refused; Gustl has no speed bar
# (MainGameSpeed44.cs, TourSpeed44.cs).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'speed44') {
    $s4port = Get-FreeUdpPort
    $setS4A = Write-Settings 'sp4a' 'Hanna' 'a0000000000000000000000000000044'
    $setS4B = Write-Settings 'sp4b' 'Gustl' 'b0000000000000000000000000000044'
    Start-Game 'sp4a' @("--host=$s4port", '--bind=127.0.0.1', '--world=Speed44', '--seed=4444', '--mp-test=sp4a', '--mp-time=200',
        "--saves=$RunDir\sp4a_saves", "--settings=$setS4A") | Out-Null
    $s4Open = Wait-Line 'sp4a' '^\[mp\] host open' 120
    Add-Result 'speed44' 'Hanna opens her world' ([bool]("$s4Open" -match ': True')) "$s4Open"
    if ($s4Open -match ': True') {
        $s4Alone = Wait-Line 'sp4a' '^\[mp\] speed44: host alone' 60
        Start-Game 'sp4b' @("--join=127.0.0.1:$s4port", '--name=Gustl', '--mp-test=sp4b', '--mp-time=120', "--saves=$RunDir\sp4b_saves", "--settings=$setS4B") | Out-Null
        Wait-Exit 'sp4b' 200 | Out-Null
        Wait-Exit 'sp4a' 120 | Out-Null
        Add-Result 'speed44' 'the host alone runs the world at 3x' ([bool]("$s4Alone" -match 'ok=True')) "$s4Alone"
        foreach ($c in @(
            @('sp4a', '^\[mp\] speed44: host with a guest', 'a guest connected: 1x, 2x refused'),
            @('sp4b', '^\[mp\] speed44: guest speed bar', 'the guest has no speed bar and runs at 1x'),
            @('sp4a', '^\[mp\] speed44: evening rest', 'the host switches the evening rest and sees the choice of the guest (0.51)'),
            @('sp4b', '^\[mp\] speed44: evening rest', 'the guest sees the switch and switches it himself (0.51)'))) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'speed44' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    Test-Errors 'speed44' @('sp4a', 'sp4b')
}

# ---------------------------------------------------------------- 0.33 world events per clan

# A dedicated server with two players: Frieda founds "Waldbund", Gustav "Seebund"; each fires the wolf chain for the own
# clan. Each sees the own question on the card (and the other clan's only in the data), the answer to the other clan's
# question is refused, the own answer counts and the own clan pays; the attack comes at the own village and the reward
# goes to the own stockpile. The server logs every entry with its team and saves them (entities/worldevents.json).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'events' -or $script:OnlyKeys -contains 'clanevents') {
    $eport = Get-FreeUdpPort
    $ejoin = "127.0.0.1:$eport"
    $setES = Write-Settings 'esrv' 'Server' 'f0000000000000000000000000000033'
    $setEA = Write-Settings 'eva' 'Frieda' 'a0000000000000000000000000000033'
    $setEB = Write-Settings 'evb' 'Gustav' 'b0000000000000000000000000000033'
    $eStop = Join-Path $RunDir 'clanevents_stop.txt'
    Start-Game 'esrv' @('--server', '--world=ClanEvents', '--seed=33', '--size=4000', "--port=$eport", '--bind=127.0.0.1',
        "--saves=$RunDir\esrv_saves", "--settings=$setES", "--stop-file=$eStop", '--quit-after=400', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $eReady = Wait-Line 'esrv' '^\[server\] ready' 90
    Add-Result 'clanevents' 'server for the clan events test starts' ([bool]$eReady) "$eReady"
    if ($eReady) {
        Start-Game 'eva' @("--join=$ejoin", '--name=Frieda', '--mp-test=eva', '--mp-time=200', "--saves=$RunDir\eva_saves", "--settings=$setEA") | Out-Null
        Start-Game 'evb' @("--join=$ejoin", '--name=Gustav', '--mp-test=evb', '--mp-time=200', "--saves=$RunDir\evb_saves", "--settings=$setEB") | Out-Null
        Wait-Exit 'eva' 300 | Out-Null
        Wait-Exit 'evb' 120 | Out-Null
        foreach ($n in @(@('eva', 'Frieda'), @('evb', 'Gustav'))) {
            $who = $n[1]
            foreach ($c in @(
                    @('^\[mp\] clanevents: team ', "$who's clan gets its own question on the card; the other clan's is not shown"),
                    @('^\[mp\] clanevents: answer to the other clan', "$who's answer to the other clan's question is refused"),
                    @('^\[mp\] clanevents: answered ', "$who answers the own question; the own clan pays"),
                    @('^\[mp\] clanevents: follow-up ', "$who sees the attack at the own village"),
                    @('^\[mp\] clanevents: reward ', "$who gets the reward in the own stockpile (3 steps)"))) {
                $l = Get-Line $n[0] $c[0]
                Add-Result 'clanevents' $c[1] ([bool]("$l" -match 'ok=True')) "$l"
            }
        }
        $fired = @(Read-Log 'esrv' | Where-Object { $_ -match '^\[events\] fired #\d+ event\.wolf_tracks chain #\d+ .* team=([2-9]|\d\d+) ' })
        $refusedE = Get-Line 'esrv' '^\[events\] answer of #\d+ to #\d+ event\.wolf_tracks of team \d+ refused: Dieses Ereignis betrifft einen anderen Clan'
        $rewards = @(Read-Log 'esrv' | Where-Object { $_ -match '^\[events\] fired #\d+ event\.wolf_reward chain #\d+ .* team=([2-9]|\d\d+) ' })
        Add-Result 'clanevents' 'the server runs a wolf chain per clan (2 questions, 2 rewards) and refuses the cross answers' ($fired.Count -ge 2 -and $rewards.Count -ge 2 -and [bool]$refusedE) "questions $($fired.Count), rewards $($rewards.Count) | $refusedE"
    }
    [IO.File]::WriteAllText($eStop, 'stop')
    Wait-Exit 'esrv' 90 | Out-Null
    if ($eReady) {
        $eWorld = Get-ChildItem "$RunDir\esrv_saves" -Recurse -Directory -Filter 'World_*' -ErrorAction SilentlyContinue | Select-Object -First 1
        $efile = if ($eWorld) { Join-Path $eWorld.FullName 'entities/worldevents.json' } else { '' }
        $ejson = if ($efile -and (Test-Path $efile)) { [IO.File]::ReadAllText($efile) } else { '' }
        Add-Result 'clanevents' 'server saves the events with their clan (entities/worldevents.json)' ([bool]($ejson -match '"team":\s*[2-9]' -and $ejson -match 'event\.wolf_reward')) "$efile"
    }
    Test-Errors 'clanevents' @('esrv', 'eva', 'evb')
}

# ---------------------------------------------------------------- 0.33 corner minimap and waypoint list (only what the client may know)

# A dedicated server: Mira founds "Kartenbund", builds two posts - "Turm Offen" (Alle, Blau) and "Geheimposten" (Nur ich,
# Rot) - and sets "Ferne Quelle" (Alle) and "Mein Versteck" (Nur ich). Bodo joins later and stands next to her posts:
# the public pennant is blue, the private one neutral; his minimap shows Mira and only the shared waypoints; "/waypoint"
# opens his list with exactly the shared ones (nearest first, nothing to change), "Ziel" works. Mira jumps 900 m away:
# she is gone from his minimap. Nothing private ever reaches Bodo's game.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'minimap') {
    $mport = Get-FreeUdpPort
    $mjoin = "127.0.0.1:$mport"
    $setMS = Write-Settings 'mmsrv' 'Server' 'f0000000000000000000000000000062'
    $setMA = Write-Settings 'mma' 'Mira' 'a0000000000000000000000000000062'
    $setMB = Write-Settings 'mmb' 'Bodo' 'b0000000000000000000000000000062'
    $mStop = Join-Path $RunDir 'minimap_stop.txt'
    Start-Game 'mmsrv' @('--server', '--world=MmTest', '--seed=62', '--size=4000', "--port=$mport", '--bind=127.0.0.1',
        "--saves=$RunDir\mmsrv_saves", "--settings=$setMS", "--stop-file=$mStop", '--quit-after=400', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $mReady = Wait-Line 'mmsrv' '^\[server\] ready' 90
    Add-Result 'minimap' 'server for the minimap test starts' ([bool]$mReady) "$mReady"
    if ($mReady) {
        Start-Game 'mma' @("--join=$mjoin", '--name=Mira', '--mp-test=mma', '--mp-time=220', "--saves=$RunDir\mma_saves", "--settings=$setMA") | Out-Null
        $mPlaced = Wait-Line 'mma' '^\[mp\] mm: placed ' 150
        Start-Game 'mmb' @("--join=$mjoin", '--name=Bodo', '--mp-test=mmb', '--mp-time=200', "--saves=$RunDir\mmb_saves", "--settings=$setMB") | Out-Null
        Wait-Exit 'mma' 320 | Out-Null
        Wait-Exit 'mmb' 120 | Out-Null
        $checks = @(
            @('mma', '^\[mp\] mm: placed ', 'Mira builds a public and a private post; her own pennants show their colours'),
            @('mmb', '^\[mp\] mm: pennants ', 'Bodo: the public pennant is blue, the private post neutral (its waypoint never reached him)'),
            @('mmb', '^\[mp\] mm: minimap shows ', 'Bodo''s minimap shows Mira and only the waypoints shared with him'),
            @('mmb', '^\[mp\] mm: foreign buildings ', 'Bodo''s minimap shows the buildings of Mira''s clan as foreign ones (0.33 N2)'),
            @('mmb', '^\[mp\] mm: forest and rocks ', 'Bodo''s minimap bakes forest and rocks; a tree felled on the server leaves it and comes back on reset (0.33 N2)'),
            @('mmb', '^\[mp\] mm: list ', '"/waypoint" opens the list: shared ones nearest first, nothing to change; "Ziel" sets the target line'),
            @('mma', '^\[mp\] mm: Mira jumped ', 'Mira jumps 900 m away'),
            @('mmb', '^\[mp\] mm: after Mira', 'Mira is gone from Bodo''s minimap')
        )
        foreach ($c in $checks) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'minimap' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
        $mLeak = @(Read-Log 'mmb' | Where-Object { $_ -match 'Geheimposten|Mein Versteck' }).Count
        Add-Result 'minimap' 'nothing private reached Bodo''s game' ($mLeak -eq 0) "mentions in Bodo's log: $mLeak"
    }
    [IO.File]::WriteAllText($mStop, 'stop')
    Wait-Exit 'mmsrv' 90 | Out-Null
    Test-Errors 'minimap' @('mmsrv', 'mma', 'mmb')
}

# ---------------------------------------------------------------- 0.40 map types

# A dedicated server creates two continents without land bridges ("mapType", "landBridges" of server.json; too small, so it grows to the type's minimum) and a
# second one a Mittelmeer (--map=); each gets one client, whose own generator must make the same ground.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'maptypes') {
    $mapCfg = Join-Path $RunDir 'maptypes_server.json'
    [IO.File]::WriteAllText($mapCfg, '{ "name": "Kontinente", "mapType": "two_continents", "landBridges": false }')
    foreach ($m in @(@('con', 'two_continents', 'Ina', '47', "--config=$mapCfg", '6000x6000'), @('sea', 'inland_sea', 'Sven', '46', '--map=Mittelmeer', '10000x10000'))) {
        $n = $m[0]
        $tport = Get-FreeUdpPort
        $tStop = Join-Path $RunDir "$($n)_stop.txt"
        $setTS = Write-Settings "$($n)srv" 'Server' "f00000000000000000000000000000$($m[3])"
        $setTC = Write-Settings "$($n)cl" $m[2] "a00000000000000000000000000000$($m[3])"
        $size = if ($n -eq 'con') { '3000' } else { '10000' }
        Start-Game "$($n)srv" @('--server', "--world=Map_$n", "--seed=$($m[3])", "--size=$size", "--port=$tport", '--bind=127.0.0.1', $m[4], '--log-map',
            "--saves=$RunDir\$($n)srv_saves", "--settings=$setTS", "--stop-file=$tStop", '--quit-after=300') -Server | Out-Null
        $tReady = Wait-Line "$($n)srv" '^\[server\] ready' 120
        Add-Result 'maptypes' "the dedicated server creates a world of type $($m[1])" ("$tReady" -match "map $($m[1]),") "$tReady"
        if ($tReady) {
            Start-Game "$($n)cl" @("--join=127.0.0.1:$tport", "--name=$($m[2])", '--mp-test=walk', '--mp-time=6', '--mp-only=maptypes', "--saves=$RunDir\$($n)cl_saves", "--settings=$setTC") | Out-Null
            Wait-Exit "$($n)cl" 120 | Out-Null
            $srvGround = (Get-Line "$($n)srv" '^\[server\] map ground: ') -replace '^.*map ground: ', ''
            $clGround = (Get-Line "$($n)cl" '^\[mp\] maptypes: ') -replace '^.*maptypes: ', ''
            Add-Result 'maptypes' "$($m[2]) (client) has the same ground as the server ($($m[1]))" ($srvGround -and $srvGround -eq $clGround -and $srvGround.StartsWith("$($m[1]) $($m[5]) ")) "$srvGround | $clGround"
            $stand = Get-Line "$($n)cl" '^\[mp\] maptypes-stand: '
            Add-Result 'maptypes' "$($m[2]) starts on dry land" ([bool]("$stand" -match 'ok=True')) "$stand"
        }
        [IO.File]::WriteAllText($tStop, 'stop')
        Wait-Exit "$($n)srv" 90 | Out-Null
        $tCfg = Get-ChildItem "$RunDir\$($n)srv_saves" -Recurse -Filter 'world_config.json' -ErrorAction SilentlyContinue | Select-Object -First 1
        $tText = if ($tCfg) { [IO.File]::ReadAllText($tCfg.FullName) } else { '' }
        Add-Result 'maptypes' "the saved world keeps the type $($m[1])" ([bool]($tText -match ('"' + $m[1] + '"'))) "$($tCfg.FullName)"
        if ($n -eq 'con') { Add-Result 'maptypes' "the saved world keeps the option landBridges = false" ([bool]($tText -match '"landBridges"\s*:\s*false')) "$($tCfg.FullName)" }
        Test-Errors 'maptypes' @("$($n)srv", "$($n)cl")
    }
}

# ---------------------------------------------------------------- biomes

# A dedicated server of its own: the world of the other scenarios (seed 1) has no desert, this one has one 2 km from the start.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'biomes') {
    $bport = Get-FreeUdpPort
    $bStop = Join-Path $RunDir 'biomes_stop.txt'
    $setBS = Write-Settings 'biosrv' 'Server' 'f0000000000000000000000000000048'
    $setBC = Write-Settings 'biocl' 'Wanda' 'a0000000000000000000000000000048'
    Start-Game 'biosrv' @('--server', '--world=Biomes', '--seed=4', '--size=10000', "--port=$bport", '--bind=127.0.0.1',
        "--saves=$RunDir\biosrv_saves", "--settings=$setBS", "--stop-file=$bStop", '--quit-after=400', '--debug-commands') -Server | Out-Null
    $bReady = Wait-Line 'biosrv' '^\[server\] ready' 90
    Add-Result 'biomes' 'server for the biome test starts' ([bool]$bReady) "$bReady"
    if ($bReady) {
        Start-Game 'biocl' @("--join=127.0.0.1:$bport", '--name=Wanda', '--mp-test=a', '--mp-time=90', '--mp-only=biomes', "--saves=$RunDir\biocl_saves", "--settings=$setBC") | Out-Null
        Wait-Exit 'biocl' 200 | Out-Null
        Test-Biomes 'biocl' 'Wanda'
    }
    [IO.File]::WriteAllText($bStop, 'stop')
    Wait-Exit 'biosrv' 90 | Out-Null
    Test-Errors 'biomes' @('biosrv', 'biocl')
}

# ---------------------------------------------------------------- 0.40 ships

# 0.52 trading ships on a dedicated server: Silke starts a trip with the window, Hauke of the same clan sees it, ends it and
# unloads; a player of another clan sees the ship only and may not order it. Then a whole trip.
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'shiptrade52') {
    $stport = Get-FreeUdpPort
    $stjoin = "127.0.0.1:$stport"
    $setTS = Write-Settings 'stsrv' 'Server' 'f0000000000000000000000000000052'
    $setTA = Write-Settings 'sta' 'Silke' 'a0000000000000000000000000000052'
    $setTB = Write-Settings 'stb' 'Hauke' 'b0000000000000000000000000000052'
    $setTC = Write-Settings 'stc' 'Fremde' 'c0000000000000000000000000000052'
    $stStop = Join-Path $RunDir 'shiptrade_stop.txt'
    Start-Game 'stsrv' @('--server', '--world=TradeTest', '--seed=1', '--size=10000', "--port=$stport", '--bind=127.0.0.1',
        "--saves=$RunDir\stsrv_saves", "--settings=$setTS", "--stop-file=$stStop", '--quit-after=700', '--debug-commands') -Server | Out-Null
    $stReady = Wait-Line 'stsrv' '^\[server\] ready' 90
    Add-Result 'shiptrade52' 'server for the trade test starts' ([bool]$stReady) "$stReady"
    if ($stReady) {
        Start-Game 'sta' @("--join=$stjoin", '--name=Silke', '--mp-test=sta', '--mp-time=560', "--saves=$RunDir\sta_saves", "--settings=$setTA") | Out-Null
        Start-Game 'stb' @("--join=$stjoin", '--name=Hauke', '--mp-test=stb', '--mp-time=500', "--saves=$RunDir\stb_saves", "--settings=$setTB") | Out-Null
        Start-Game 'stc' @("--join=$stjoin", '--name=Fremde', '--mp-test=stc', '--mp-time=400', "--saves=$RunDir\stc_saves", "--settings=$setTC") | Out-Null
        Wait-Exit 'sta' 600 | Out-Null
        Wait-Exit 'stb' 60 | Out-Null
        Wait-Exit 'stc' 60 | Out-Null
        $checks = @(
            @('sta', '^\[mp\] shiptrade: ways found ', 'the window finds a settlement the ship reaches'),
            @('sta', '^\[mp\] shiptrade: visited ', 'Silke starts a trip with the window, the ship loads'),
            @('stb', '^\[mp\] shiptrade: mate sees ', 'Hauke (same clan) sees trip and hold'),
            @('stb', '^\[mp\] shiptrade: mate ends ', 'he ends the trip and unloads'),
            @('sta', '^\[mp\] shiptrade: clan mate ', 'nothing is lost: the goods are back in the store'),
            @('stc', '^\[mp\] shiptrade: stranger', 'another clan sees neither hold nor trip and gives no orders'),
            @('sta', '^\[mp\] shiptrade: back with ', 'a whole trip brings the goods into the store')
        )
        foreach ($c in $checks) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'shiptrade52' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    [IO.File]::WriteAllText($stStop, 'stop')
    Wait-Exit 'stsrv' 90 | Out-Null
    Test-Errors 'shiptrade52' @('stsrv', 'sta', 'stb', 'stc')
}

# A dedicated server: Silke orders a ship in a harbour and goes aboard with two workers; Hauke boards the same ship, both
# sail out; his game ends at sea, his seat stays and he is aboard again after joining (shc). Back at the coast everybody
# gets off; a sinking ship puts Silke ashore; the server saves the remaining ship (entities/boats.json).
if ($script:OnlyKeys.Count -eq 0 -or $script:OnlyKeys -contains 'ships40') {
    $shport = Get-FreeUdpPort
    $shjoin = "127.0.0.1:$shport"
    $setSS = Write-Settings 'shsrv' 'Server' 'f0000000000000000000000000000040'
    $setSA = Write-Settings 'sha' 'Silke' 'a0000000000000000000000000000040'
    $setSB = Write-Settings 'shb' 'Hauke' 'b0000000000000000000000000000040'
    $shStop = Join-Path $RunDir 'ships_stop.txt'
    Start-Game 'shsrv' @('--server', '--world=ShipTest', '--seed=1', '--size=10000', "--port=$shport", '--bind=127.0.0.1',
        "--saves=$RunDir\shsrv_saves", "--settings=$setSS", "--stop-file=$shStop", '--quit-after=700', '--debug-commands', '--village-sites-only') -Server | Out-Null
    $shReady = Wait-Line 'shsrv' '^\[server\] ready' 90
    Add-Result 'ships40' 'server for the ship test starts' ([bool]$shReady) "$shReady"
    if ($shReady) {
        Start-Game 'sha' @("--join=$shjoin", '--name=Silke', '--mp-test=sha', '--mp-time=560', "--saves=$RunDir\sha_saves", "--settings=$setSA") | Out-Null
        Wait-Line 'sha' '^\[mp\] ships: aboard ' 240 | Out-Null
        Start-Game 'shb' @("--join=$shjoin", '--name=Hauke', '--mp-test=shb', '--mp-time=260', "--saves=$RunDir\shb_saves", "--settings=$setSB") | Out-Null
        Wait-Exit 'shb' 320 | Out-Null
        Wait-Line 'sha' '^\[mp\] ships: seat kept ' 60 | Out-Null
        Start-Game 'shc' @("--join=$shjoin", '--name=Hauke', '--mp-test=shc', '--mp-time=200', "--saves=$RunDir\shb_saves", "--settings=$setSB") | Out-Null
        Wait-Exit 'shc' 300 | Out-Null
        Wait-Exit 'sha' 200 | Out-Null
        $checks = @(
            @('sha', '^\[mp\] ships: harbour ', 'Silke orders a ship in the harbour; it is launched'),
            @('sha', '^\[mp\] ships: aboard ', 'Silke and two workers go aboard; the workers are no longer on land'),
            @('shb', '^\[mp\] ships: guest aboard ', 'Hauke boards the same ship and is carried out to sea'),
            @('sha', '^\[mp\] ships: voyage ', 'the ship sails out with both, the heroes move with it'),
            @('sha', '^\[mp\] ships: seat kept ', 'Hauke leaves the game at sea: his seat stays'),
            @('shc', '^\[mp\] ships: rejoined ', 'Hauke joins again and is aboard'),
            @('sha', '^\[mp\] ships: home ', 'back at the coast everybody gets off on land'),
            @('shc', '^\[mp\] ships: guest off ', 'Hauke stands on land too'),
            @('sha', '^\[mp\] ships: sunk ', 'the ship sinks with Silke aboard: she is on land, alive')
        )
        foreach ($c in $checks) {
            $l = Get-Line $c[0] $c[1]
            Add-Result 'ships40' $c[2] ([bool]("$l" -match 'ok=True')) "$l"
        }
    }
    [IO.File]::WriteAllText($shStop, 'stop')
    Wait-Exit 'shsrv' 90 | Out-Null
    $shWorld = Get-ChildItem "$RunDir\shsrv_saves" -Directory -Recurse -ErrorAction SilentlyContinue | Where-Object { Test-Path (Join-Path $_.FullName 'entities/boats.json') } | Select-Object -First 1
    $shJson = if ($shWorld) { [IO.File]::ReadAllText((Join-Path $shWorld.FullName 'entities/boats.json')) } else { '' }
    Add-Result 'ships40' 'the server saves the ships (entities/boats.json)' ([bool]($shJson -match 'large')) "$($shJson.Length) characters"
    Test-Errors 'ships40' @('shsrv', 'sha', 'shb', 'shc')
}

# ---------------------------------------------------------------- scenario 2: host ("Fuer Mitspieler oeffnen")

if (-not $SkipHost -and $script:RunHost) {
    $script:SharedWorld = 'host'
    $H = 'host'
    $port2 = Get-FreeUdpPort
    $idH = 'e0000000000000000000000000000005'
    $idD = 'd0000000000000000000000000000004'
    $setH = Write-Settings 'hanna' 'Hanna' $idH
    $setD = Write-Settings 'dora' 'Dora' $idD
    $hostSaves = Join-Path $RunDir 'host_saves'
    Start-Game 'hanna' (@("--host=$port2", '--bind=127.0.0.1', '--world=HostTest', '--seed=777', '--mp-test=host', '--mp-time=1160',
        "--saves=$hostSaves", "--settings=$setH") + $script:MpOnlyArg) | Out-Null
    $open = Wait-Line 'hanna' '^\[mp\] host open' 120
    Add-Result $H 'host opens its world on 127.0.0.1' ([bool]("$open" -match ': True')) "$open"
    if ($open -match ': True') {
        Start-Game 'dora' (@("--join=127.0.0.1:$port2", '--name=Dora', '--mp-test=walk', '--mp-time=1100', "--saves=$RunDir\dora_saves", "--settings=$setD") + $script:MpOnlyArg) | Out-Null
        $dJoined = Wait-Line 'dora' '^\[mp\] joined as' 300
        Add-Result $H 'Dora joins the host' ([bool]$dJoined) "$dJoined"
        Wait-Exit 'dora' 1250 | Out-Null
        if ($script:Trouble['dora'] -and -not $script:Procs['hanna'].HasExited) { Stop-Process -Id $script:Procs['hanna'].Id -Force -ErrorAction SilentlyContinue } # she would wait 20 minutes for nobody
    }
    Wait-Exit 'hanna' 1310 | Out-Null
    if ($open -match ': True') {
        $welcome = Get-Line 'dora' '^\[net\] welcome'
        Add-Result $H 'host keeps colour 0, guest gets another' ($welcome -match 'colour [1-7] ' -and (Get-Line 'dora' '^\[mp\] players') -match 'Hanna#1/c0') "$welcome"
        Test-Seen $H 'hanna' 'dora' 'Dora'
        Test-Seen $H 'dora' 'hanna' 'Hanna'
        Test-Seen $H 'hanna' 'dora' 'Dora' 'figure'
        Test-Seen $H 'dora' 'hanna' 'Hanna' 'figure'
        $w = Get-ChildItem $hostSaves -Directory -Filter 'World_*' | Select-Object -First 1
        $ok = $w -and (Test-Path (Join-Path $w.FullName "players\$idD.json")) -and (Test-Path (Join-Path $w.FullName 'players\local.json'))
        Add-Result $H "host saves the guest's file next to its own" ([bool]$ok) "$($w.FullName)\players"
        Test-Errors $H @('hanna', 'dora')
        # 0.40: Dora walks through her portals, the host sees the warm-up at both ends and the arrival (TourPortalGate40.cs).
        $pgD = Get-Line 'dora' '^\[mp\] portals: walked into'
        Add-Result 'portals' 'Dora walks into the bound portal and back (0.40)' ([bool]("$pgD" -match 'ok=True')) "$pgD"
        $pgH = Get-Line 'hanna' '^\[mp\] portal watch:'
        Add-Result 'portals' "Hanna (host) sees the beams of Dora's trip and her arrival (0.40)" ([bool]("$pgH" -match 'ok=True')) "$pgH"
        $drinkD = Test-CraftVitals 'crafting+vitals' 'dora' 'Dora (client of the host)'
        Test-BuildStations 'building' 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Clock $H 'dora' 'Dora (client of the host)' 'hanna'
        # Levels (stage 11): Dora walks up onto a platform, the host sees her figure on +1.
        $lvlD = Get-Line 'dora' '^\[mp\] level:'
        Add-Result 'levels' 'Dora walks up stairs onto a platform (level +1)' ([bool]("$lvlD" -match 'up=True')) "$lvlD"
        $machD = Get-Line 'dora' '^\[mp\] machine:'
        Add-Result 'machines' 'Dora places a saw, puts wood in and takes planks out' ([bool]("$machD" -match 'ok=True')) "$machD"
        $seenUp = Get-Line 'hanna' '^\[mp\] seen-level .* level=1 .*name=Dora$'
        Add-Result 'levels' 'Hanna (host) sees Dora on level +1' ([bool]$seenUp) "$seenUp"
        # Energy (stage 24): Dora powers a lamp with a burner generator, the host sees it powered.
        $powD = Get-Line 'dora' '^\[mp\] power:'
        Add-Result 'power' 'Dora powers a lamp (generator + pole + lamp)' ([bool]("$powD" -match 'lamp=1\.00 ok=True')) "$powD"
        $seenLamp = Get-Line 'hanna' '^\[mp\] seen-lamp .* power=1\.00'
        Add-Result 'power' "Hanna (host) sees Dora's lamp powered" ([bool]$seenLamp) "$seenLamp"
        # Generator (0.32): fuel is lit at once (taking the rest out keeps the lamp lit), Deaktiviert / Aktiviert.
        $genD = Get-Line 'dora' '^\[mp\] generator:'
        Add-Result 'generator' 'Dora: put-in fuel is lit at once, stored fuel taken out keeps the lamp lit, off and on' ([bool]("$genD" -match 'ok=True')) "$genD"
        if ("$genD" -match 'generator: #(\d+) ') {
            $gid = $Matches[1]
            $gOff = Get-Line 'hanna' "^\[mp\] seen-generator id=$gid off=True burn=item\.wood"
            $gOn = Get-Line 'hanna' "^\[mp\] seen-generator id=$gid off=False burn=item\.wood"
            Add-Result 'generator' "Hanna (host) sees Dora's generator burning, switched off (log kept) and on" ([bool]$gOff -and [bool]$gOn) "$gOff | $gOn"
        } else { Add-Result 'generator' "Hanna (host) sees Dora's generator burning, switched off (log kept) and on" $false 'no generator line' }
        # Hochspannungsmast (0.33): Dora places two pylons 19 m apart, both mirrors link them in one network.
        $pyD = Get-Line 'dora' '^\[mp\] pylon:'
        Add-Result 'pylon' 'Dora places two Hochspannungsmasten 16-19 m apart and they link' ([bool]("$pyD" -match 'ok=True')) "$pyD"
        if ("$pyD" -match 'pylon: #(\d+) #(\d+) ') {
            $pa = $Matches[1]; $pb = $Matches[2]
            $pSeen = Get-Line 'hanna' "^\[mp\] seen-pylon id=$pa linked=(.*,)?$pb(,|$)"
            Add-Result 'pylon' "Hanna (host) sees Dora's pylons linked" ([bool]$pSeen) "$pSeen"
        } else { Add-Result 'pylon' "Hanna (host) sees Dora's pylons linked" $false 'no pylon line' }
        # Worker units (0.11): Dora (client) commands workers, the host sees them walk and the tree fall.
        $wD = Get-Line 'dora' '^\[mp\] workers:'
        Add-Result 'workers' 'Dora (client of the host) spawns and commands workers to fell a tree' ([bool]("$wD" -match 'ok=True')) "$wD"
        if ("$wD" -match 'spawned=#(\d+).* tree=(\S+)') {
            $uid = $Matches[1]; $tid = [regex]::Escape($Matches[2])
            $hm = Get-Line 'hanna' "^\[mp\] unit-moved #$uid "
            $hd = Get-Line 'hanna' "^\[mp\] node $tid depleted=True"
            Add-Result 'workers' "Hanna (host) sees Dora's workers walk and the tree fall" ([bool]$hm -and [bool]$hd) "$hm | $hd"
        } else { Add-Result 'workers' "Hanna (host) sees Dora's workers walk and the tree fall" $false 'no workers line' }
        # Tools (0.13): Dora's worker breaks its axe and fetches a flint axe; the host sees both changes; Dora's own axe breaks.
        $tD = Get-Line 'dora' '^\[mp\] tools: worker'
        Add-Result 'tools' "Dora (client of the host): her worker breaks its axe and fetches a flint axe from the stockpile" ([bool]("$tD" -match 'ok=True')) "$tD"
        $thD = Get-Line 'dora' '^\[mp\] tools: hero'
        Add-Result 'tools' "Dora's own axe wears out and breaks" ([bool]("$thD" -match 'ok=True')) "$thD"
        if ("$tD" -match 'worker #(\d+)') {
            $tuid = $Matches[1]
            $hb = Get-Line 'hanna' "^\[mp\] unit-tools~ #$tuid tool0=- "
            $hf = Get-Line 'hanna' "^\[mp\] unit-tools~ #$tuid tool0=item\.flint_axe "
            Add-Result 'tools' "Hanna (host) sees the axe of Dora's worker break and the flint axe arrive" ([bool]$hb -and [bool]$hf) "$hb | $hf"
        } else { Add-Result 'tools' "Hanna (host) sees the axe of Dora's worker break and the flint axe arrive" $false 'no tools line' }
        # Village (0.11): Dora deposits and builds a storehouse site, the host sees stockpile and site progress.
        $finD = Test-Village 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Food 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Construction 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Orders 'dora' 'Dora' @('hanna') 'Hanna (host)' -SeesStop
        Test-Controls 'dora' 'Dora'
        Test-Mine 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Iron 'dora' 'Dora' 'hanna' 'Hanna (host)' # 0.34
        Test-Forestry 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-BuildingUi 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-FieldCare 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Animals 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Ramp 'dora' 'Dora' 'hanna' 'Hanna (host)' -HostWalker 'hanna'
        Test-Toolmaking 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Combat 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Defense 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Walls 'dora' 'Dora' 'hanna' 'Hanna (host)' # 0.31
        Test-Ways 'dora' 'Dora' 'hanna' 'Hanna (host)' -HostWalker 'hanna' # 0.37; 0.38 the host climbs too
        Test-Wall40 'dora' 'Dora' 'hanna' 'Hanna (host)' # 0.40
        Test-Sync36 'dora' 'Dora' # 0.36
        Test-Upgrades 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-BuildingWindows 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Industry 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Caves 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-CaveFight40 'dora' 'Dora' # 0.40
        Test-Caves38 'dora' 'Dora' 'hanna' 'Hanna (host)' # 0.38
        Test-Factions 'dora' 'Dora' 'hanna' 'Hanna (host)' -authority 'hanna'
        Test-Runes 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-HeroSkills 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Ui34 'dora' 'Dora' # 0.34
        Test-WorldEvents 'dora' 'Dora' 'hanna' 'Hanna (host)' 'hanna' -HostLate # 0.17
        Test-Intelligence 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-WorkerLevels 'dora' 'Dora' 'hanna' 'Hanna (host)' # 0.30
        Test-Scripts 'dora' 'Dora' 'hanna' 'Hanna (host)' 'hanna' 'Hanna (host)' # 0.18
        Test-Seasons 'dora' 'Dora' 'hanna' 'Hanna (host)' 'hanna' # 0.19
        # The host keeps running after Dora left (her well worker still fills the water stock): one of the states
        # the host saw must be exactly the last one Dora saw.
        $hvAll = @(Read-Log 'hanna' | Where-Object { $_ -match '^\[mp\] village~ ' } | ForEach-Object { if ($_ -match 'village~ (.*)$') { $Matches[1] } })
        $hvText = $hvAll | Where-Object { (Strip-Gathered $_) -eq (Strip-Gathered $finD) } | Select-Object -Last 1
        if (-not $hvText) { $hvText = if ($hvAll.Count -gt 0) { $hvAll[-1] } else { '!' } }
        Add-Result 'village' "Hanna (host) sees Dora's stockpile" ((Strip-Gathered $hvText) -eq (Strip-Gathered $finD) -and $finD -match 'item\.') "Dora: $finD | Hanna: $hvText"
        # Research and ages (0.12): Dora (client) advances to Dorf, the host sees the new age and the unlocked school.
        $techD = Get-Line 'dora' '^\[mp\] tech: '
        Add-Result 'research' 'Dora (client of the host) researches a tech and advances to Dorf' ([bool]("$techD" -match 'ok=True')) "$techD"
        $techH = Get-Line 'hanna' '^\[mp\] tech~ .*age=age\.village .*school=open'
        Add-Result 'research' "Hanna (host) sees Dora's new age and the unlocked school" ([bool]$techH) "$techH"
        $res2D = Get-Line 'dora' '^\[mp\] research2: '
        Add-Result 'research' 'Dora (client of the host) pays a research with wood from her inventory; the shown capacity stays (0.36)' ([bool]("$res2D" -match 'ok=True')) "$res2D"
        $techH2 = Get-Line 'hanna' '^\[mp\] tech~ .*tech\.storage_pits.* storage=1'
        Add-Result 'research' "Hanna (host) sees Dora's Vorratsgruben and the unlocked store level (0.36)" ([bool]$techH2) "$techH2"
        $resBD = Get-Line 'dora' '^\[mp\] research-building: '
        Add-Result 'research' 'Dora (client of the host): a school tech sent to the town centre is refused (0.31)' ([bool]("$resBD" -match 'ok=True')) "$resBD"
        # Town centre (0.13): Dora (client) takes stone out and drinks; Hanna (host) sees the stockpile change.
        Test-TownCentre 'dora' 'Dora' @('hanna') 'Hanna (host)'
        Test-FoodStock 'dora' 'Dora' @('hanna') 'Hanna (host)'
        Test-StockTabs 'dora' 'Dora' @('hanna') 'Hanna (host)' # 0.32
        Test-Weapons 'dora' 'Dora' # 0.34 (client of the host)
        Test-Economy36 'dora' 'Dora' # 0.36 (client of the host)
        Test-Materials39 'dora' 'Dora' 'hanna' 'Hanna (host)' # 0.39
        Test-WorkOrders 'dora' 'Dora'
        # Job board (0.12): Dora raises "Bauen" (JobPriorityCommand), idle workers build her site; the host sees the priority.
        $jD = Get-Line 'dora' '^\[mp\] jobs: '
        Add-Result 'jobs' 'Dora (client of the host) raises "Bauen": idle workers build a storehouse site by themselves' ([bool]("$jD" -match 'ok=True')) "$jD"
        $hj = Get-Line 'hanna' '^\[mp\] jobs-config team=1 .*food=1 build=5'
        Add-Result 'jobs' "Hanna (host) sees Dora's job priorities (0.13 levels: Nahrung Sehr niedrig, Bauen Sehr hoch)" ([bool]$hj) "$hj"
        # Job logic (0.15): the same on a client of the host.
        $jlD = Get-Line 'dora' '^\[mp\] joblogic: '
        Add-Result 'joblogic' "Dora (client of the host): full wood store without gatherers, never over the cap; idle workers build her site" ([bool]("$jlD" -match 'ok=True')) "$jlD"
    }
}

$script:SharedWorld = ''
if ($ready -or -not $SkipHost) {
    Add-Result 'crafting+vitals' 'a client drinks from water through the rules' (([bool]("$drinkA" -match 'ok=True')) -or ([bool]("$drinkD" -match 'ok=True'))) "Anna: $drinkA | Dora: $drinkD"
}

# ---------------------------------------------------------------- report

Stop-Games
# A selected group without a single check: a basic step before it failed (0.46: "nothing ran" must never be green).
foreach ($g in @($script:GroupKeys.Keys | Sort-Object)) {
    if ($script:OnlyKeys.Count -gt 0 -and -not ($script:GroupKeys[$g] | Where-Object { $script:OnlyKeys -contains $_ })) { continue }
    if ($SkipHost -and @('power', 'generator', 'pylon') -contains $g) { continue } # only checked with the host
    if (@($script:Results | Where-Object { $_.Group -eq $g }).Count -gt 0) { continue }
    $why = if ($script:Trouble.Count) { ($script:Trouble.Keys | Sort-Object | ForEach-Object { "$_ $($script:Trouble[$_])" }) -join ' | ' } else { 'no check of it ran' }
    $script:NotRun.Add([pscustomobject]@{ Group = $g; Why = $why })
    $script:Results.Add([pscustomobject]@{ Group = $g; Name = 'the checks of this group'; Ok = $false; Detail = "not run because $why"; NotRun = $true })
}
Write-Host ''
$failed = 0; $rulesFailed = 0; $allLines = @()
foreach ($r in $script:Results) {
    $tag = if ($r.Ok) { 'PASS' } else { 'FAIL' }
    $line = "{0} [{1}] {2}: {3}" -f $tag, $r.Group, $r.Name, $r.Detail
    $allLines += $line
    if (-not $r.Ok -and -not $r.NotRun) { Write-Host $line } # passed checks: only in results.txt
    if (-not $r.Ok) { if ($r.Group -eq 'needs rules') { $rulesFailed++ } else { $failed++ } }
}
[IO.File]::WriteAllLines((Join-Path $RunDir 'results.txt'), [string[]]$allLines)
foreach ($n in ($script:NotRun | Group-Object Group, { $_.Why -replace '; last lines: .*$', '' })) { Write-Host ("FAIL [{0}] {1} checks not run because {2}" -f $n.Group[0].Group, $n.Count, ($n.Group[0].Why -replace '; last lines: .*$', '')) }
foreach ($n in @($script:StartCrash.Keys | Sort-Object)) { Write-Host "START CRASH ${n}: the engine ended with $($script:StartCrash[$n]) before the game's first line; it was started once more" }
if ($failed + $rulesFailed -eq 0) { Write-Host 'ALLES OK' }
Write-Host ("{0} checks, {1} failed; needs-rules checks failed: {2}. Logs: {3}" -f $script:Results.Count, ($failed + $rulesFailed), $rulesFailed, $RunDir)
if ($failed -gt 0 -or ($Strict -and $rulesFailed -gt 0)) { exit 1 }
exit 0

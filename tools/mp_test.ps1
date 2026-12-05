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
.PARAMETER Only      Focused run: comma-separated feature keys (crafting, vitals, building, stations, levels,
                     machines, power, workers, village, research, jobs, food, jump, mods). Only these feature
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
    [string]$Only = ''
)

$ErrorActionPreference = 'Stop'
$Project = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path $Godot)) { throw "Godot not found: $Godot" }
if (-not $RunDir) { $RunDir = Join-Path ([IO.Path]::GetTempPath()) ('ms_mptest_' + (Get-Date -Format 'yyyyMMdd_HHmmss')) }
New-Item -ItemType Directory -Force $RunDir | Out-Null
$RunDir = (Resolve-Path $RunDir).Path
Write-Host "run folder: $RunDir"

$script:Results = New-Object System.Collections.Generic.List[object]
$script:Procs = @{}
$Inv = [Globalization.CultureInfo]::InvariantCulture

# ---------------------------------------------------------------- helpers

function Get-FreeUdpPort {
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
    $all = @()
    if ($Server -or -not $Windowed) { $all += '--headless' }
    $all += @('--path', $Project, '--') + $gameArgs
    $out = Join-Path $RunDir "$name.out"
    $err = Join-Path $RunDir "$name.err"
    $p = Start-Process -FilePath $Godot -ArgumentList (($all | ForEach-Object { Quote $_ }) -join ' ') `
        -RedirectStandardOutput $out -RedirectStandardError $err -PassThru -NoNewWindow
    $null = $p.Handle # keeps the exit code readable after the process ended (Windows PowerShell)
    $script:Procs[$name] = $p
    Write-Host ("{0:HH:mm:ss} started {1} (pid {2})" -f (Get-Date), $name, $p.Id)
    return $p
}

function Read-Log([string]$name) {
    $path = Join-Path $RunDir "$name.out"
    if (-not (Test-Path $path)) { return @() }
    # The file is still being written: open it shared.
    $fs = [IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
    try {
        $sr = New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8)
        $text = $sr.ReadToEnd()
    } finally { $fs.Close() }
    return $text -split "`r?`n"
}

function Wait-Line([string]$name, [string]$pattern, [int]$seconds) {
    $end = (Get-Date).AddSeconds($seconds)
    while ((Get-Date) -lt $end) {
        $hit = Read-Log $name | Where-Object { $_ -match $pattern } | Select-Object -First 1
        if ($hit) { return $hit }
        $p = $script:Procs[$name]
        if ($p -and $p.HasExited) { return $null }
        Start-Sleep -Milliseconds 500
    }
    return $null
}

function Wait-Exit([string]$name, [int]$seconds) {
    $p = $script:Procs[$name]
    if (-not $p.WaitForExit($seconds * 1000)) {
        Write-Host "$name did not finish within $seconds s, stopping it"
        Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue
        return $false
    }
    Write-Host ("{0:HH:mm:ss} {1} finished (exit {2})" -f (Get-Date), $name, $p.ExitCode)
    return $true
}

$script:OnlyKeys = @($Only -split ',' | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ })
# Feature check groups and the -Only keys that keep them (other groups: connection, sync, logs - always checked).
$script:GroupKeys = @{ 'crafting+vitals' = @('crafting', 'vitals'); 'building' = @('building', 'stations'); 'levels' = @('levels');
    'machines' = @('machines'); 'power' = @('power'); 'workers' = @('workers'); 'village' = @('village'); 'food' = @('food');
    'research' = @('research'); 'jobs' = @('jobs'); 'jump' = @('jump'); 'mods' = @('mods') }
$script:MpOnlyArg = if ($script:OnlyKeys.Count -gt 0) { @("--mp-only=$($script:OnlyKeys -join ',')") } else { @() }

function Add-Result([string]$group, [string]$name, [bool]$ok, [string]$detail) {
    if ($script:OnlyKeys.Count -gt 0 -and $script:GroupKeys.ContainsKey($group) -and -not ($script:GroupKeys[$group] | Where-Object { $script:OnlyKeys -contains $_ })) { return }
    $script:Results.Add([pscustomobject]@{ Group = $group; Name = $name; Ok = $ok; Detail = $detail })
}

function Get-Samples([string]$name, [string]$kind) {
    $list = New-Object System.Collections.Generic.List[object]
    foreach ($line in Read-Log $name) {
        if ($kind -eq 'self' -and $line -match '^\[mp\] self t=(\d+) x=(\S+) z=(\S+)') {
            $list.Add([pscustomobject]@{ T = [long]$Matches[1]; X = [double]::Parse($Matches[2], $Inv); Z = [double]::Parse($Matches[3], $Inv); Name = '' })
        } elseif ($kind -eq 'seen' -and $line -match '^\[mp\] seen t=(\d+) id=(\d+) x=(\S+) z=(\S+) n=(\d+) name=(.+)$') {
            $list.Add([pscustomobject]@{ T = [long]$Matches[1]; X = [double]::Parse($Matches[3], $Inv); Z = [double]::Parse($Matches[4], $Inv); Name = $Matches[6].Trim() })
        } elseif ($kind -eq 'figure' -and $line -match '^\[mp\] figure t=(\d+) id=(\d+) x=(\S+) z=(\S+) visible=True name=(.+)$') {
            $list.Add([pscustomobject]@{ T = [long]$Matches[1]; X = [double]::Parse($Matches[3], $Inv); Z = [double]::Parse($Matches[4], $Inv); Name = $Matches[5].Trim() })
        }
    }
    return $list
}

# Did $viewer see $mover where $mover really was? Compares the viewer's last received state ('seen')
# or the drawn figure ('figure', WorldView.Remotes) with the mover's own position at the same
# wall-clock time (both log 4 times a second).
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
    $j = 0
    foreach ($s in $seen) {
        while ($j -lt $self.Count - 1 -and [Math]::Abs($self[$j + 1].T - $s.T) -le [Math]::Abs($self[$j].T - $s.T)) { $j++ }
        $o = $self[$j]
        if ([Math]::Abs($o.T - $s.T) -gt 200) { continue }
        $matched++
        $d = [Math]::Sqrt(($o.X - $s.X) * ($o.X - $s.X) + ($o.Z - $s.Z) * ($o.Z - $s.Z))
        if ($d -le 2.5) { $close++ }
        if ($d -gt $worst) { $worst = $d }
    }
    $share = if ($matched -gt 0) { $close / $matched } else { 0 }
    $ok = ($matched -ge 8) -and ($share -ge 0.8) -and ($range -ge 5)
    Add-Result $group $what $ok ("{0} samples, {1:P0} within 2.5 m of the real position (worst {2:0.0} m), moved {3:0.0} m" -f $matched, $share, $worst, $range)
}

function Get-Line([string]$name, [string]$pattern) { return (Read-Log $name | Where-Object { $_ -match $pattern } | Select-Object -Last 1) }
# Stockpile text without the wood count: worker units keep delivering wood while the clients compare (0.11).
function Strip-Gathered([string]$t) { return ($t -replace 'item\.wood=\d+ ?', '').Trim() }
function Get-FirstLine([string]$name, [string]$pattern) { return (Read-Log $name | Where-Object { $_ -match $pattern } | Select-Object -First 1) }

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
    return (Get-Line $name '^\[mp\] drink:')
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
        if ($_ -match $re) {
            [pscustomobject]@{ Line = $_; Weather = $Matches[3]; H = [double]::Parse($Matches[4], $Inv); Now = [double]::Parse($Matches[5], $Inv)
                Rate = [double]::Parse($Matches[6], $Inv); Slot = [long]$Matches[7] }
        } })
}

function Test-Clock([string]$group, [string]$client, [string]$label, [string]$ref) {
    $c = Get-ClockSamples $client | Select-Object -Last 1
    $refs = Get-ClockSamples $ref
    $ok = $false
    $detail = "client: $($c.Line) | $($refs.Count) reference lines"
    if ($c -and $refs.Count -gt 0) {
        $r = $refs | Sort-Object { [Math]::Abs($_.Now - $c.Now) } | Select-Object -First 1
        $expected = $r.H + ($c.Now - $r.Now) * $r.Rate
        $diffMin = [Math]::Abs($c.H - $expected) * 60
        $sameSlot = $c.Slot -eq $r.Slot
        $ok = ($diffMin -lt 5) -and ((-not $sameSlot) -or ($c.Weather -eq $r.Weather))
        $note = if ($sameSlot) { '' } else { ' (other weather slot, not compared)' }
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
    $final = Get-Line $name '^\[mp\] village-final '
    $fin = if ("$final" -match 'village-final (.*)$') { $Matches[1] } else { '-' }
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
        Add-Result 'food' "$observerLabel sees ${label}'s field grow and its grain" (($GrainOnly -or [bool]$grown) -and [bool]$grain) "$grown | $grain"
        if (-not $GrainOnly) {
            $prio = Get-Line $observer '^\[mp\] jobs-config team=1 .*food=3'
            Add-Result 'food' "$observerLabel sees ${label}'s ""Nahrung"" priority that employed the farmer" ([bool]$prio -and "$f" -match 'employed=True') "$prio"
        }
    } else { Add-Result 'food' "$observerLabel sees ${label}'s field grow and its grain" $false "no field: $f" }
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

Start-Game 'server' @('--server', '--world=MpTest', '--seed=1', '--size=10000', "--port=$port", '--bind=127.0.0.1',
    "--saves=$serverSaves", "--settings=$setS", "--stop-file=$stopFile", '--quit-after=900', '--log-time', '--debug-commands', '--village-sites-only') -Server | Out-Null
$ready = Wait-Line 'server' '^\[server\] ready' 60
Add-Result $G 'dedicated server starts on 127.0.0.1' ([bool]$ready -and [bool](Get-Line 'server' "listening on 127\.0\.0\.1:$port")) "$ready"

if ($ready) {
    Start-Game 'anna' (@("--join=$join", '--name=Anna', '--mp-test=a', '--mp-time=420', "--saves=$RunDir\anna_saves", "--settings=$setA") + $script:MpOnlyArg) | Out-Null
    $aJoined = Wait-Line 'anna' '^\[mp\] joined as' 120
    Start-Game 'ben' (@("--join=$join", '--name=Ben', '--mp-test=b', '--mp-time=70', "--saves=$RunDir\ben_saves", "--settings=$setB") + $script:MpOnlyArg) | Out-Null
    $bJoined = Wait-Line 'ben' '^\[mp\] joined as' 120
    Add-Result $G 'Anna connects' ([bool]$aJoined) "$aJoined"
    Add-Result $G 'Ben connects' ([bool]$bJoined) "$bJoined"

    if ($aJoined) {
        Start-Game 'anna2' @("--join=$join", '--name=Anna', '--mp-test=reject', '--mp-time=10', "--saves=$RunDir\anna2_saves", "--settings=$setC") | Out-Null
        Wait-Exit 'anna2' 120 | Out-Null
        $rej = Get-Line 'anna2' '^\[mp\] join failed'
        Add-Result $G 'second "Anna" is rejected (name taken)' ([bool]$rej -and $rej -match 'vergeben' -and $script:Procs['anna2'].ExitCode -eq 0) "$rej"
    }

    # Data mods (stage 5): server and client load the same mods; a client with an extra mod is refused.
    if ($aJoined) {
        $srvMods = Get-Line 'server' '^\[mods\] \d+ active'
        $annaMods = Get-Line 'anna' '^\[mp\] mods:'
        $srvList = if ($srvMods -match 'active \((.*)\), \d+ disabled') { $Matches[1] } else { '?' }
        $annaList = if ($annaMods -match '^\[mp\] mods: (.*?) \|') { $Matches[1] } else { '!' }
        Add-Result 'mods' 'client and server report the same mods' ($srvList -eq $annaList -and $srvList -match 'example') "server: $srvList | Anna: $annaList"
        Add-Result 'mods' 'the spawn signpost comes with the snapshot' ($annaMods -match 'entity\.signpost') "$annaMods"
        $extra = Join-Path $RunDir 'extra_mods\zz_extra'
        New-Item -ItemType Directory -Force (Join-Path $extra 'data') | Out-Null
        [IO.File]::WriteAllText((Join-Path $extra 'mod.json'), '{"id": "zz.extra", "name": "Extra-Mod", "version": "0.1"}')
        [IO.File]::WriteAllText((Join-Path $extra 'data\items.json'), '{"items": [{"id": "item.extra_test", "name": "Testding"}]}')
        $setM = Write-Settings 'mona' 'Mona' 'a0000000000000000000000000000007'
        Start-Game 'mona' @("--join=$join", '--name=Mona', '--mp-test=reject', '--mp-time=10', "--saves=$RunDir\mona_saves", "--settings=$setM", "--mods=$RunDir\extra_mods") | Out-Null
        Wait-Exit 'mona' 120 | Out-Null
        $mrej = Get-Line 'mona' '^\[mp\] join failed'
        Add-Result 'mods' 'a client with an extra mod is refused' ([bool]$mrej -and $mrej -match 'Mods passen nicht zum Server' -and $script:Procs['mona'].ExitCode -eq 0) "$mrej"
    }

    if ($bJoined) {
        Wait-Exit 'ben' 180 | Out-Null
        Start-Game 'ben_rejoin' @("--join=$join", '--name=Ben', '--mp-test=rejoin', '--mp-time=8', "--saves=$RunDir\ben_saves", "--settings=$setB") | Out-Null
        Wait-Exit 'ben_rejoin' 150 | Out-Null

        # Crash: Ben's game is killed (no goodbye) and he joins again before the server noticed.
        Start-Game 'ben_crash' @("--join=$join", '--name=Ben', '--mp-test=rejoin', '--mp-time=60', "--saves=$RunDir\ben_saves", "--settings=$setB") | Out-Null
        $crashJoined = Wait-Line 'ben_crash' '^\[mp\] joined as' 120
        Start-Sleep -Seconds 2
        Stop-Process -Id $script:Procs['ben_crash'].Id -Force -ErrorAction SilentlyContinue
        Start-Game 'ben_again' @("--join=$join", '--name=Ben', '--mp-test=rejoin', '--mp-time=6', "--saves=$RunDir\ben_saves", "--settings=$setB") | Out-Null
        Wait-Exit 'ben_again' 150 | Out-Null
        $replaced = Get-Line 'server' "^\[server\] 'Ben' #\d+ is replaced by a new connection"
        $againJoined = Get-Line 'ben_again' '^\[mp\] joined as'
        Add-Result $G 'rejoin after a crash replaces the stale connection' ([bool]$crashJoined -and [bool]$replaced -and [bool]$againJoined) "$replaced | $againJoined"
    }
    if ($aJoined) { Wait-Exit 'anna' 600 | Out-Null }
    # Carl joins after Anna left: her chest and its content must come with the snapshot.
    if ($aJoined) {
        $setK = Write-Settings 'carl' 'Carl' 'c0000000000000000000000000000006'
        Start-Game 'carl' @("--join=$join", '--name=Carl', '--mp-test=rejoin', '--mp-time=6', "--saves=$RunDir\carl_saves", "--settings=$setK") | Out-Null
        Wait-Exit 'carl' 150 | Out-Null
    }
}
[IO.File]::WriteAllText($stopFile, 'stop')
Wait-Exit 'server' 60 | Out-Null

if ($ready) {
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
    Add-Result $G 'leaving is announced to the others (quit)' ($left -match '\(quit\)') "$left"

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
    Add-Result $G 'rejoin restores position and inventory' ($rejoinOk -and [bool]$fromFile) $detail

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
    $carlV = Get-FirstLine 'carl' '^\[mp\] village= '
    $carlFin = if ("$carlV" -match 'village= (.*)$') { $Matches[1] } else { '!' }
    Add-Result 'village' 'Carl (joining later) sees the stockpile Anna left' ((Strip-Gathered $carlFin) -eq (Strip-Gathered $finA) -and $finA -match 'item\.') "Anna: $finA | Carl: $carlFin"
    # Research and ages (0.12, Main.MpTech / MpWatchTech): Anna researches Tragekoerbe and advances to Dorf;
    # Carl (joining later) gets age, techs and the unlocked school with the snapshot; the server saves tech.json.
    $techA = Get-Line 'anna' '^\[mp\] tech: '
    Add-Result 'research' 'Anna researches a tech and advances to Dorf through the research window; the school unlocks' ([bool]("$techA" -match 'ok=True')) "$techA"
    $techC = Get-FirstLine 'carl' '^\[mp\] tech= '
    Add-Result 'research' 'Carl (joining later) sees age Dorf, the researched tech and the unlocked school' ([bool]("$techC" -match 'age=age\.village .*tech\.baskets.* school=open')) "$techC"
    $tfile = if ($world) { Join-Path $world.FullName 'entities/tech.json' } else { '' }
    Add-Result 'research' 'server saves the research state (entities/tech.json)' ([bool]($tfile -and (Test-Path $tfile) -and ((Get-Content $tfile -Raw) -match 'age\.village'))) "$tfile"
    # Job board (0.12, Main.MpJobs): Anna raises "Bauen", idle workers build a storehouse site by themselves.
    $jA = Get-Line 'anna' '^\[mp\] jobs: '
    Add-Result 'jobs' 'Anna raises "Bauen": idle workers build a storehouse site by themselves, capacity +100' ([bool]("$jA" -match 'ok=True')) "$jA"
    # Jumping (0.10, Main.MpJump / Main.WatchRemoteJumps): Ben jumps, Anna sees his figure go up and come down.
    $jumpB = Get-Line 'ben' '^\[mp\] jump:'
    Add-Result 'jump' 'Ben jumps and lands' ([bool]("$jumpB" -match 'ok=True')) "$jumpB"
    $seenJump = Get-Line 'anna' '^\[mp\] seen-jump .*name=Ben$'
    $seenOk = $false
    if ($seenJump -match 'peak=(\S+) landed=True') { $seenOk = [double]::Parse($Matches[1], $Inv) -ge 0.6 }
    Add-Result 'jump' "Anna sees Ben's figure jump up and come down" $seenOk "$seenJump"
    # Worker units (0.11, Main.MpWorkers / Main.MpWatchUnits): Anna spawns workers (debug command) and sends them to a tree;
    # Carl, joining after Anna left, gets them with the snapshot; the server saves them.
    $wA = Get-Line 'anna' '^\[mp\] workers:'
    Add-Result 'workers' 'Anna spawns workers and orders them to a tree: they walk, chop, carry and fell it' ([bool]("$wA" -match 'ok=True')) "$wA"
    if ("$wA" -match 'spawned=#(\d+)') {
        $uid = $Matches[1]
        $cseen = Get-Line 'carl' "^\[mp\] unit= #$uid "
        Add-Result 'workers' "Carl (joining later) gets Anna's workers with the snapshot" ([bool]$cseen) "$cseen"
    } else { Add-Result 'workers' "Carl (joining later) gets Anna's workers with the snapshot" $false 'no workers line' }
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

# ---------------------------------------------------------------- scenario 2: host ("Fuer Mitspieler oeffnen")

if (-not $SkipHost) {
    $H = 'host'
    $port2 = Get-FreeUdpPort
    $idH = 'e0000000000000000000000000000005'
    $idD = 'd0000000000000000000000000000004'
    $setH = Write-Settings 'hanna' 'Hanna' $idH
    $setD = Write-Settings 'dora' 'Dora' $idD
    $hostSaves = Join-Path $RunDir 'host_saves'
    Start-Game 'hanna' (@("--host=$port2", '--bind=127.0.0.1', '--world=HostTest', '--seed=777', '--mp-test=host', '--mp-time=390',
        "--saves=$hostSaves", "--settings=$setH") + $script:MpOnlyArg) | Out-Null
    $open = Wait-Line 'hanna' '^\[mp\] host open' 120
    Add-Result $H 'host opens its world on 127.0.0.1' ($open -match ': True') "$open"
    if ($open -match ': True') {
        Start-Game 'dora' (@("--join=127.0.0.1:$port2", '--name=Dora', '--mp-test=walk', '--mp-time=330', "--saves=$RunDir\dora_saves", "--settings=$setD") + $script:MpOnlyArg) | Out-Null
        $dJoined = Wait-Line 'dora' '^\[mp\] joined as' 120
        Add-Result $H 'Dora joins the host' ([bool]$dJoined) "$dJoined"
        Wait-Exit 'dora' 480 | Out-Null
    }
    Wait-Exit 'hanna' 540 | Out-Null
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
        # Worker units (0.11): Dora (client) commands workers, the host sees them walk and the tree fall.
        $wD = Get-Line 'dora' '^\[mp\] workers:'
        Add-Result 'workers' 'Dora (client of the host) spawns and commands workers to fell a tree' ([bool]("$wD" -match 'ok=True')) "$wD"
        if ("$wD" -match 'spawned=#(\d+).* tree=(\S+)') {
            $uid = $Matches[1]; $tid = [regex]::Escape($Matches[2])
            $hm = Get-Line 'hanna' "^\[mp\] unit-moved #$uid "
            $hd = Get-Line 'hanna' "^\[mp\] node $tid depleted=True"
            Add-Result 'workers' "Hanna (host) sees Dora's workers walk and the tree fall" ([bool]$hm -and [bool]$hd) "$hm | $hd"
        } else { Add-Result 'workers' "Hanna (host) sees Dora's workers walk and the tree fall" $false 'no workers line' }
        # Village (0.11): Dora deposits and builds a storehouse site, the host sees stockpile and site progress.
        $finD = Test-Village 'dora' 'Dora' 'hanna' 'Hanna (host)'
        Test-Food 'dora' 'Dora' 'hanna' 'Hanna (host)'
        $hv = Get-Line 'hanna' '^\[mp\] village~ '
        $hvText = if ("$hv" -match 'village~ (.*)$') { $Matches[1] } else { '!' }
        Add-Result 'village' "Hanna (host) sees Dora's stockpile" ((Strip-Gathered $hvText) -eq (Strip-Gathered $finD) -and $finD -match 'item\.') "Dora: $finD | Hanna: $hvText"
        # Research and ages (0.12): Dora (client) advances to Dorf, the host sees the new age and the unlocked school.
        $techD = Get-Line 'dora' '^\[mp\] tech: '
        Add-Result 'research' 'Dora (client of the host) researches a tech and advances to Dorf' ([bool]("$techD" -match 'ok=True')) "$techD"
        $techH = Get-Line 'hanna' '^\[mp\] tech~ .*age=age\.village .*school=open'
        Add-Result 'research' "Hanna (host) sees Dora's new age and the unlocked school" ([bool]$techH) "$techH"
        # Job board (0.12): Dora raises "Bauen" (JobPriorityCommand), idle workers build her site; the host sees the priority.
        $jD = Get-Line 'dora' '^\[mp\] jobs: '
        Add-Result 'jobs' 'Dora (client of the host) raises "Bauen": idle workers build a storehouse site by themselves' ([bool]("$jD" -match 'ok=True')) "$jD"
        $hj = Get-Line 'hanna' '^\[mp\] jobs-config team=1 .*build=3'
        Add-Result 'jobs' "Hanna (host) sees Dora's job priority" ([bool]$hj) "$hj"
    }
}

if ($ready -or -not $SkipHost) {
    Add-Result 'crafting+vitals' 'a client drinks from water through the rules' (([bool]("$drinkA" -match 'ok=True')) -or ([bool]("$drinkD" -match 'ok=True'))) "Anna: $drinkA | Dora: $drinkD"
}

# ---------------------------------------------------------------- report

foreach ($p in $script:Procs.Values) { if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } }
Write-Host ''
$failed = 0; $rulesFailed = 0
foreach ($r in $script:Results) {
    $tag = if ($r.Ok) { 'PASS' } else { 'FAIL' }
    Write-Host ("{0} [{1}] {2}: {3}" -f $tag, $r.Group, $r.Name, $r.Detail)
    if (-not $r.Ok) { if ($r.Group -eq 'needs rules') { $rulesFailed++ } else { $failed++ } }
}
Write-Host ''
Write-Host ("{0} checks, {1} failed; needs-rules checks failed: {2}. Logs: {3}" -f $script:Results.Count, ($failed + $rulesFailed), $rulesFailed, $RunDir)
if ($failed -gt 0 -or ($Strict -and $rulesFailed -gt 0)) { exit 1 }
exit 0

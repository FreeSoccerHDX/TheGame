<#
.SYNOPSIS
  Full (or focused) test of a project folder in about 10 parallel processes: tour shards + multiplayer shards (0.34).

.DESCRIPTION
  1. Builds the project once (dotnet build) and imports it once (godot --import --headless), then copies the built
     folder into one worker copy per shard (<WorkDir>\w01, w02, ...), so no two shards share a project folder.
  2. Tour shards: the keys of Main.TourSteps() (read from src/Main/Main.cs) are cut into contiguous blocks in tour order,
     balanced by the seconds per step in tools/test_times.json. Shard T1 runs exactly the start of the full tour
     (pseudo key "intro" = walk/gather intro and the save/load end, all steps before "workers", workers, village, ...);
     every other shard starts with "workers,village" and then runs its block. Blocks stay in tour order, so a step still
     follows the steps it came after in the full run (except those in other blocks); $TourNeeds below adds extra
     prerequisites to a shard if a step ever needs a step from farther back.
  3. Multiplayer shards: the -Only keys of tools/mp_test.ps1 ($script:GroupKeys) are spread over the shards (longest
     first). Keys that share a check group or an own server (crafting+vitals, building+stations, events+clanevents,
     cavalry+siege+raids) stay together. The first shard makes all connection checks (mp_test.ps1 -Connection full), the
     others run with -Connection short (only the shared worlds their keys need). Each shard gets its own run folder and its own port range (-PortBase, 20 ports
     per shard, port 8765 is never used).
  4. All shards run at once.
  5. Reruns (0.49): when all shards are finished, every red key runs once more, alone, in the existing worker copies:
     a tour key as "workers,village,<key>" in a fresh world, an mp key with its own mp_test.ps1 run, the core tests as a
     whole. Failures that belong to no key (connection checks, exceptions, a shard without a result) rerun the keys of
     their shard, for a red connection check with -Connection full, all other mp reruns are short; steps and mp checks that
     never ran because their shard or a game died are run now. Red again = real failure. Green alone =
     "wackelig" (flaky): listed with its first line and added to <WorkRoot>\flaky.json. A log that does not add up
     (failed count and failed lines differ) is a real failure. With too many red keys, or when most shards died,
     nothing is rerun: then something basic is broken.
  6. One summary: per shard and rerun checks/failures/minutes, every red line, total time.

  Exit code: 0 = everything green the first time, 1 = real failure, 2 = only flaky keys (no clean pass).

  Focused (small changes): -Only <tour keys> and/or -MpOnly <mp keys>. Only those run (tour keys get "workers,village"
  in front when they come after the village step), still split over up to -TourShards / -MpShards processes.

.PARAMETER Project     Project folder to test (default: the folder this script belongs to).
.PARAMETER Tag         Run tag (default: date_time); work folder <WorkDir> = <WorkRoot>\<Tag>.
.PARAMETER WorkRoot    Where the worker copies go (default %TEMP%\gw_ptest). Must lie outside the project: dotnet build
                       compiles every .cs file below the project folder.
.PARAMETER TourShards  Tour processes (default 5; 0 = no tour).
.PARAMETER MpShards    mp_test.ps1 parts (default 10; 0 = no multiplayer test). Each starts 3-5 Godot processes. They wait in a
                       queue, see -Load.
.PARAMETER Load        How much may run at the same time (default 9): a tour shard counts 1, a multiplayer part 2. Tour shards
                       start first; with 5 of them 2 multiplayer parts run beside them, later 4. (0.49: all at once were about
                       30 games, they stood still for minutes and no multiplayer part finished in time.)
.PARAMETER Only        Focused tour: comma-separated TourSteps keys (also "intro").
.PARAMETER MpOnly      Focused multiplayer test: comma-separated mp_test.ps1 -Only keys.
.PARAMETER SkipBuild   Reuse the worker copies of an earlier run with the same -Tag (no build, import or copy).
.PARAMETER SaveTimes   Write the measured tour step times into <Project>\tools\test_times.json.
.PARAMETER PortBase    First UDP port of the multiplayer shards (default 47200; shard i uses PortBase + 20*i ...).
.PARAMETER NetTimeoutMs  ENet timeout of the multiplayer games (default 60000 instead of the game's 12 s): under the load of
                       ~25 games a client can stall longer than 12 s while it loads the world and was dropped.
.PARAMETER TimeoutMinutes  A shard still running this long after its own start is stopped and counted as failed (default 45).
.PARAMETER CpuShare    Share of the logical CPU cores the run may use (default 1, see -MinFree). The script pins itself to that many
                       cores and runs at BelowNormal priority; every Godot, dotnet and mp_test process it starts inherits
                       both, so the PC stays usable (about 70-80 % load). 1 = all cores.
.PARAMETER OtherCpu    Before the build and before the reruns: wait until programs outside the tests (everything that does not run
                       at BelowNormal or Idle priority) use less than this percentage of the CPU for a minute (default 40;
                       0 = do not wait). The tests run at BelowNormal and starve beside them: games stood still for minutes
                       and healthy checks turned red.
.PARAMETER OtherWaitMinutes  Longest such wait (default 60); then the run starts anyway, with a warning.
.PARAMETER DryRun      Only print the shards.
.PARAMETER NoRetry     No reruns: every red check is a failure (exit 1).
.PARAMETER MinFree     Percent of CPU, RAM, GPU and GPU memory that stay free for the user (default 15, 0 = no check). While one of
                       them is shorter, no further test starts; running ones go on. With clearly more free (10 points) the
                       next one starts, one every 20 s, so a run is as fast as the PC allows. -Load and -RetryParallel
                       are only the upper limits.
.PARAMETER RetryParallel  Reruns at the same time (default 6, at most one per worker copy).
.PARAMETER RetryMaxKeys   With more reruns than this for red keys nothing is rerun (default 25).
.PARAMETER RetryOf     Tag or folder of a finished run: read its logs again and do its reruns now (after -NoRetry or an
                       interrupted run); no build, no shards. With -DryRun only print what would be rerun and, where the
                       rerun logs (logs\R01.log ...) exist, the decision; writes nothing.
.PARAMETER SkipCore    Do not run tools/CoreTests (they run beside the shards by default).
.PARAMETER ShowAll     Print progress and the whole summary. Default: only "ALLES OK" or the failed checks; the details are
                       in <WorkDir>\summary.txt and <WorkDir>\logs.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\test_parallel.ps1 -Project C:\...\src34 -Tag rc1
  powershell -ExecutionPolicy Bypass -File tools\test_parallel.ps1 -Only minimap,wplist -MpOnly minimap,waypoints
  powershell -ExecutionPolicy Bypass -File tools\test_parallel.ps1 -DryRun
#>
param(
    [string]$Project = '',
    [string]$Tag = '',
    [string]$WorkRoot = '',
    [int]$TourShards = 8,
    [int]$MpShards = 10,
    [int]$Load = 24,
    [string]$Only = '',
    [string]$MpOnly = '',
    [switch]$SkipBuild,
    [switch]$SaveTimes,
    [int]$PortBase = 47200,
    [int]$TimeoutMinutes = 45,
    [int]$NetTimeoutMs = 60000,
    [double]$CpuShare = 1,
    [int]$MinFree = 15,
    [int]$OtherCpu = 0,
    [int]$OtherWaitMinutes = 60,
    [switch]$DryRun,
    [switch]$SkipCore,
    [switch]$ShowAll,
    [switch]$NoRetry,
    [int]$RetryParallel = 6,
    [int]$RetryMaxKeys = 25,
    [string]$RetryOf = '',
    [string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
)

$ErrorActionPreference = 'Stop'
function Write-Info([string]$text) { if ($ShowAll -or $DryRun) { Write-Host $text } }
# 0.43: limit the run to a share of the cores (children inherit affinity and priority)
if ($CpuShare -gt 0 -and -not $DryRun) {
    $cores = [Environment]::ProcessorCount
    $use = [Math]::Max(1, [Math]::Min($cores, [int][Math]::Floor($cores * $CpuShare)))
    $self = [System.Diagnostics.Process]::GetCurrentProcess()
    try { $self.ProcessorAffinity = [IntPtr]([long][Math]::Pow(2, $use) - 1); $self.PriorityClass = 'BelowNormal' } catch { Write-Info "CPU limit not set: $_" }
    Write-Info "CPU: $use of $cores cores, priority BelowNormal"
}
if (-not $Project) { $Project = Split-Path -Parent $PSScriptRoot }
$Project = (Resolve-Path $Project).Path
if (-not (Test-Path (Join-Path $Project 'project.godot'))) { throw "no project.godot in $Project" }
if (-not (Test-Path $Godot)) { throw "Godot not found: $Godot" }
if (-not $Tag) { $Tag = Get-Date -Format 'yyyyMMdd_HHmmss' }
if (-not $WorkRoot) { $WorkRoot = Join-Path ([IO.Path]::GetTempPath()) 'gw_ptest' }
if ($RetryOf) {
    $dir = if (Test-Path (Join-Path $RetryOf 'logs')) { $RetryOf } else { Join-Path $WorkRoot $RetryOf }
    if (-not (Test-Path (Join-Path $dir 'summary.txt'))) { throw "-RetryOf: no summary.txt in $dir" }
    $dir = (Resolve-Path $dir).Path.TrimEnd([char]92); $WorkRoot = Split-Path -Parent $dir; $Tag = Split-Path -Leaf $dir
    $TourShards = 0; $MpShards = 0 # its shards are read from the summary
}
New-Item -ItemType Directory -Force $WorkRoot | Out-Null
$WorkRoot = (Resolve-Path $WorkRoot).Path
# Not inside the project: dotnet build compiles every .cs file below the project folder, the copies' too.
if (($WorkRoot.TrimEnd([char]92) + [char]92).StartsWith($Project.TrimEnd([char]92) + [char]92, [StringComparison]::OrdinalIgnoreCase)) { throw "-WorkRoot $WorkRoot lies inside the project $Project (dotnet build would compile the copies): choose a folder outside" }
if (-not $RetryOf) { New-Item -ItemType File -Force (Join-Path $WorkRoot '.gdignore') | Out-Null }
$WorkDir = Join-Path $WorkRoot $Tag
$LogDir = Join-Path $WorkDir 'logs'
$Inv = [Globalization.CultureInfo]::InvariantCulture

# ---------------------------------------------------------------- step lists and times

# Extra prerequisites: a step that needs another step from farther back in the tour (key -> keys to run before it).
# Steps are written to run with "workers,village" in front (docs/TESTING.md); add an entry here if one does not.
$TourNeeds = @{ }
$TourLoadSec = 45    # menu, new world, settle (every tour shard)
# Shared worlds of a multiplayer shard (0.49, measured: 277 s with -Connection full, 109 s short, each with "doors" = 35 s).
$MpServerSec = 75    # Anna's server, Ben, Carl
$MpHostSec = 95      # the host and Dora
$MpRejoinSec = 70    # Ben's rejoins, the second "Anna"

$mainCs = Get-Content (Join-Path $Project 'src\Main\Main.cs') -Raw -Encoding UTF8
$i0 = $mainCs.IndexOf('TourSteps() => new()')
if ($i0 -lt 0) { throw 'TourSteps() not found in src/Main/Main.cs' }
$body = $mainCs.Substring($i0, $mainCs.IndexOf('};', $i0) - $i0)
$tourKeys = @([regex]::Matches($body, '\("([a-z0-9]+)",\s*Tour') | ForEach-Object { $_.Groups[1].Value })
$tourIndex = @{ }; for ($q = 0; $q -lt $tourKeys.Count; $q++) { $tourIndex[$tourKeys[$q]] = $q }
$tourMethods = @{ }; foreach ($m in [regex]::Matches($body, '\("([a-z0-9]+)",\s*(Tour\w+)')) { $tourMethods[$m.Groups[2].Value] = $m.Groups[1].Value } # step method -> key
$iWorkers = [array]::IndexOf($tourKeys, 'workers'); $iVillage = [array]::IndexOf($tourKeys, 'village')
if ($iWorkers -lt 0 -or $iVillage -lt 0) { throw 'tour keys workers/village not found' }

$mpText = Get-Content (Join-Path $Project 'tools\mp_test.ps1') -Raw -Encoding UTF8
$gk = [regex]::Match($mpText, '\$script:GroupKeys = @\{(.*?)\}\r?\n', 'Singleline').Groups[1].Value
$mpGroups = @([regex]::Matches($gk, "=\s*@\(([^)]*)\)") | ForEach-Object { , @([regex]::Matches($_.Groups[1].Value, "'([a-z0-9_]+)'") | ForEach-Object { $_.Groups[1].Value }) })
$mpGroupKeys = @{ }; foreach ($m in [regex]::Matches($gk, "'([^']+)'\s*=\s*@\(([^)]*)\)")) { $mpGroupKeys[$m.Groups[1].Value] = @([regex]::Matches($m.Groups[2].Value, "'([a-z0-9_]+)'") | ForEach-Object { $_.Groups[1].Value }) } # check group -> keys
# Which shared worlds a key needs with -Connection short (the same lists decide it in mp_test.ps1).
function Read-MpList([string]$pattern) {
    $m = [regex]::Match($mpText, $pattern + '[^@]*@\(([^)]*)\)', 'Singleline')
    if (-not $m.Success) { throw "could not read $pattern from tools/mp_test.ps1" }
    return @([regex]::Matches($m.Groups[1].Value, "'([a-z0-9_]+)'") | ForEach-Object { $_.Groups[1].Value })
}
$mpOwnWorld = Read-MpList '\$script:OwnWorldKeys ='; $mpServerOnly = Read-MpList '\$script:ServerOnlyKeys ='
$mpRejoin = Read-MpList '\$script:RunRejoin = -not \$script:Short -or @\(\$sharedKeys \| Where-Object \{'
function MpBase([string[]]$keys, [bool]$full) {
    $shared = @($keys | Where-Object { $mpOwnWorld -notcontains $_ }); $c = 0
    if ($full -or $shared.Count) { $c += $MpServerSec }
    if ($full -or @($shared | Where-Object { $mpServerOnly -notcontains $_ }).Count) { $c += $MpHostSec }
    if ($full -or @($shared | Where-Object { $mpRejoin -contains $_ }).Count) { $c += $MpRejoinSec }
    return $c
}
$mpKeys = @($mpGroups | ForEach-Object { $_ } | Select-Object -Unique)
if ($mpKeys.Count -lt 10) { throw 'could not read $script:GroupKeys from tools/mp_test.ps1' }
# Keys that must stay in one shard: same check group, same own server, or one runs the other.
$mpTogether = New-Object System.Collections.Generic.List[object]
$mpTogether.Add(@('crafting', 'vitals')); $mpTogether.Add(@('cavalry', 'siege', 'raids'))
foreach ($g in $mpGroups) { if ($g.Count -gt 1) { $mpTogether.Add($g) } }

$times = @{ tour = @{ }; mp = @{ }; tourDefault = 20.0; mpDefault = 20.0 }
$TimesNote = 'Seconds per tour step (measured, "[auto] tour time") and per multiplayer -Only key (estimate, calibrated on the shard times of the 0.42 full run). tools/test_parallel.ps1 balances its shards by them. Update the tour part: test_parallel.ps1 -SaveTimes (full run, or -Only <keys> -MpShards 0 -SkipCore -SaveTimes for new steps; only measured keys change), or copy <WorkDir>\tour_times.json here. The mp part is kept by hand (docs/TESTING.md).'
$timesFile = Join-Path $Project 'tools\test_times.json'
if (Test-Path $timesFile) {
    $j = Get-Content $timesFile -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach ($part in 'tour', 'mp') { if ($j.$part) { foreach ($p in $j.$part.PSObject.Properties) { $times[$part][$p.Name] = [double]$p.Value } } }
    if ($j.tourDefault) { $times.tourDefault = [double]$j.tourDefault }
    if ($j.mpDefault) { $times.mpDefault = [double]$j.mpDefault }
}
function TourSec([string]$k) { if ($times.tour.ContainsKey($k)) { return $times.tour[$k] } if ($k -eq 'intro') { return 100.0 } if ($k -eq 'outro') { return 30.0 } return $times.tourDefault }
function MpSec([string]$k) { if ($times.mp.ContainsKey($k)) { return $times.mp[$k] } return $times.mpDefault }
# 0.43: name the steps without a time (they count with the default; measure them with -Only <keys> -SaveTimes).
$noTime = @($tourKeys | Where-Object { -not $times.tour.ContainsKey($_) })
if ($noTime.Count) { Write-Info ("tour steps without a time in test_times.json ({0} s each): {1}" -f $times.tourDefault, ($noTime -join ',')) }
$noTime = @($mpKeys | Where-Object { -not $times.mp.ContainsKey($_) })
if ($noTime.Count) { Write-Info ("mp keys without a time in test_times.json ({0} s each): {1}" -f $times.mpDefault, ($noTime -join ',')) }
function Split-Keys([string]$s) { return @($s -split ',' | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ }) }

# ---------------------------------------------------------------- tour shards

# Keys a tour shard really runs (tour order): its block, needs, "workers,village" when a key comes after them.
function Complete-TourShard([string[]]$keys) {
    $set = New-Object System.Collections.Generic.HashSet[string]
    foreach ($k in $keys) { [void]$set.Add($k) }
    $changed = $true
    while ($changed) {
        $changed = $false
        foreach ($k in @($set)) { if ($TourNeeds.ContainsKey($k)) { foreach ($n in (Split-Keys $TourNeeds[$k])) { if ($set.Add($n)) { $changed = $true } } } }
    }
    foreach ($k in @($set)) { if ($tourIndex.ContainsKey($k) -and $tourIndex[$k] -gt $iVillage) { [void]$set.Add('workers'); [void]$set.Add('village'); break } }
    $ordered = @($tourKeys | Where-Object { $set.Contains($_) })
    if ($set.Contains('intro')) { $ordered = @('intro') + $ordered }
    return $ordered
}
function TourCost([string[]]$keys) {
    $c = $TourLoadSec
    foreach ($k in (Complete-TourShard $keys)) { $c += TourSec $k; if ($k -eq 'intro') { $c += TourSec 'outro' } }
    return $c
}
# Contiguous blocks (units in order) into at most $n shards with the smallest largest shard (binary search + greedy).
function Split-Contiguous($units, [int]$n) {
    if ($units.Count -eq 0) { return @() }
    function Fill([double]$cap) {
        $shards = New-Object System.Collections.Generic.List[object]
        $cur = @()
        foreach ($u in $units) {
            if ($cur.Count -gt 0 -and (TourCost ($cur + $u)) -gt $cap) { $shards.Add($cur); $cur = @() }
            $cur = $cur + $u
        }
        if ($cur.Count -gt 0) { $shards.Add($cur) }
        return , $shards
    }
    $lo = 0.0; foreach ($u in $units) { $lo = [Math]::Max($lo, (TourCost $u)) }
    $hi = TourCost (@($units | ForEach-Object { $_ }))
    $best = Fill $hi
    for ($it = 0; $it -lt 30; $it++) {
        $mid = ($lo + $hi) / 2
        $s = Fill $mid
        if ($s.Count -le $n) { $best = $s; $hi = $mid } else { $lo = $mid }
    }
    return , $best
}

$tourShardList = @()
if ($TourShards -gt 0) {
    if ($Only) {
        $want = Split-Keys $Only
        $bad = @($want | Where-Object { $_ -ne 'intro' -and $tourKeys -notcontains $_ })
        if ($bad.Count) { throw "unknown tour key(s): $($bad -join ', '). Keys: intro, $($tourKeys -join ', ')" }
        $rest = @($tourKeys | Where-Object { $want -contains $_ -and $_ -ne 'workers' -and $_ -ne 'village' })
        $units = New-Object System.Collections.Generic.List[object]
        # Steps before "workers" build on each other (building -> stations -> levels ...): one unit with intro.
        $early = @($rest | Where-Object { [array]::IndexOf($tourKeys, $_) -lt $iWorkers })
        $head = @(); if ($want -contains 'intro') { $head += 'intro' }; $head += $early
        if (($want -contains 'workers' -or $want -contains 'village') -and @($rest | Where-Object { [array]::IndexOf($tourKeys, $_) -gt $iVillage }).Count -eq 0) { $head += @('workers', 'village') }
        if ($head.Count) { $units.Add([string[]]$head) }
        foreach ($k in $rest) { if ($early -notcontains $k) { $units.Add([string[]]@($k)) } }
    } else {
        $units = New-Object System.Collections.Generic.List[object]
        $units.Add([string[]](@('intro') + $tourKeys[0..$iVillage]))  # T1 = the start of the full tour
        foreach ($k in $tourKeys[($iVillage + 1)..($tourKeys.Count - 1)]) { $units.Add([string[]]@($k)) }
    }
    $blocks = Split-Contiguous $units $TourShards
    $n = 0
    foreach ($b in $blocks) {
        $n++
        $keys = Complete-TourShard @($b | ForEach-Object { $_ })
        $tourShardList += [pscustomobject]@{ Name = "T$n"; Kind = 'tour'; Keys = ($keys -join ','); Est = (TourCost $keys); Connection = '' }
    }
}

# ---------------------------------------------------------------- multiplayer shards

$mpShardList = @()
if ($MpShards -gt 0) {
    $want = if ($MpOnly) { Split-Keys $MpOnly } else { $mpKeys }
    $bad = @($want | Where-Object { $mpKeys -notcontains $_ })
    if ($bad.Count) { throw "unknown mp key(s): $($bad -join ', '). Keys: $($mpKeys -join ', ')" }
    # Atoms: union of the wanted keys over the "together" lists (focused runs only keep the wanted keys).
    $atoms = New-Object System.Collections.Generic.List[object]
    $seen = @{ }
    foreach ($k in $want) {
        if ($seen.ContainsKey($k)) { continue }
        $atom = @($k); $grow = $true
        while ($grow) {
            $grow = $false
            foreach ($t in $mpTogether) {
                if (@($t | Where-Object { $atom -contains $_ }).Count -gt 0) {
                    foreach ($x in $t) { if ($want -contains $x -and $atom -notcontains $x) { $atom += $x; $grow = $true } }
                }
            }
        }
        foreach ($x in $atom) { $seen[$x] = $true }
        $atoms.Add($atom)
    }
    # A focused run: no more parts than the work is worth (every part starts its own worlds, about 10 min of tests each).
    if ($MpOnly -and -not $PSBoundParameters.ContainsKey('MpShards')) {
        $MpShards = [Math]::Max(1, [Math]::Min($MpShards, [int][Math]::Ceiling((($want | ForEach-Object { MpSec $_ }) | Measure-Object -Sum).Sum / 600)))
    }
    # The first shard makes all connection checks (-Connection full), the others only what their keys need: the cost of a
    # shard depends on its keys, so each key goes where the shard ends up shortest.
    $bins = @(1..([Math]::Min($MpShards, $atoms.Count)) | ForEach-Object { [pscustomobject]@{ Keys = @(); Full = ($_ -eq 1); Sec = 0.0 } })
    $left = $atoms.Count
    foreach ($a in ($atoms | Sort-Object { - (($_ | ForEach-Object { MpSec $_ }) | Measure-Object -Sum).Sum })) {
        $empty = @($bins | Where-Object { $_.Keys.Count -eq 0 })
        $best = $null; $bestSec = 0.0
        foreach ($b in $(if ($left -le $empty.Count) { $empty } else { $bins })) { # no shard may stay without a key
            $sec = (MpBase ($b.Keys + $a) $b.Full) + (($b.Keys + $a | ForEach-Object { MpSec $_ }) | Measure-Object -Sum).Sum
            if (-not $best -or $sec -lt $bestSec) { $best = $b; $bestSec = $sec }
        }
        $best.Keys += $a; $best.Sec = $bestSec; $left--
    }
    $n = 0
    foreach ($b in $bins) {
        $n++
        $keys = @($mpKeys | Where-Object { $b.Keys -contains $_ })
        $mpShardList += [pscustomobject]@{ Name = "M$n"; Kind = 'mp'; Keys = ($keys -join ','); Est = $b.Sec; Connection = $(if ($b.Full) { 'full' } else { 'short' }) }
    }
}

$shards = @($tourShardList) + @($mpShardList)
if ($RetryOf) {
    # The shards of that run, from the last line of its summary.
    $oldSummary = @(Get-Content (Join-Path $WorkDir 'summary.txt') -Encoding UTF8)
    if ("$($oldSummary | Where-Object { $_ -match '^total ' } | Select-Object -Last 1)" -notmatch '; shards: (.+); logs ') { throw "-RetryOf: no shard list in $WorkDir\summary.txt" }
    $shards = @($Matches[1] -split ' \| ' | ForEach-Object { $nk = $_ -split '=', 2; [pscustomobject]@{ Name = $nk[0]; Kind = $(if ($nk[0] -like 'T*') { 'tour' } else { 'mp' }); Keys = $nk[1]; Est = 0; Connection = $(if ($nk[0] -like 'T*') { '' } else { 'full' }) } })
    # Which shard made all connection checks (runs before 0.49: every one).
    foreach ($l in $oldSummary) { if ($l -match '^connection checks: ') { foreach ($s in $shards) { if ($l -match "\b$($s.Name) (full|short)\b") { $s.Connection = $Matches[1] } } } }
}
if ($shards.Count -eq 0) { throw 'nothing to run' }
Write-Info ("project {0}`nwork    {1}" -f $Project, $WorkDir)
foreach ($s in $shards) { Write-Info ("  {0,-3} ~{1,4:0} s  {2}{3}" -f $s.Name, $s.Est, $(if ($s.Connection) { "[$($s.Connection)] " }), $s.Keys) }
if ($DryRun -and -not $RetryOf) { return }

# ---------------------------------------------------------------- CPU load of other programs

if (-not ('GwCpu' -as [type])) {
    Add-Type 'using System.Runtime.InteropServices; public static class GwCpu { [DllImport("kernel32.dll")] public static extern bool GetSystemTimes(out long idle, out long kernel, out long user); }'
}
$script:cpuLast = $null
# CPU use since the last call in percent of the machine, without processes at BelowNormal or Idle priority (tests, also
# those of other runs). $null at the first call. Processes that ended in between count as others: measure in short steps.
function Measure-OtherCpu {
    $idle = [long]0; $kernel = [long]0; $user = [long]0
    if (-not [GwCpu]::GetSystemTimes([ref]$idle, [ref]$kernel, [ref]$user)) { return $null }
    $low = @{ }
    foreach ($p in [System.Diagnostics.Process]::GetProcesses()) {
        # Id 0 is the idle process; protected system processes refuse the question and count as others.
        try { if ($p.Id -ne 0 -and @('BelowNormal', 'Idle') -contains "$($p.PriorityClass)") { $low["$($p.Id) $($p.StartTime.Ticks)"] = $p.TotalProcessorTime.Ticks } } catch { } finally { $p.Dispose() }
    }
    $old = $script:cpuLast; $script:cpuLast = [pscustomobject]@{ Idle = $idle; All = ($kernel + $user); Low = $low } # kernel contains idle
    if (-not $old -or $script:cpuLast.All -le $old.All) { return $null }
    $lowTicks = [long]0
    foreach ($k in $low.Keys) { $lowTicks += $low[$k] - $(if ($old.Low.ContainsKey($k)) { $old.Low[$k] } else { 0 }) }
    $all = $script:cpuLast.All - $old.All
    return [Math]::Max(0.0, [Math]::Min(100.0, 100.0 * ($all - ($idle - $old.Idle) - $lowTicks) / $all))
}
function Wait-OtherCpu([string]$before) {
    if ($OtherCpu -le 0) { return }
    $since = Get-Date; $calm = 0; $told = $false
    $null = Measure-OtherCpu
    while ($calm -lt 6) {
        Start-Sleep -Seconds 10
        $now = Measure-OtherCpu
        if ($null -eq $now -or $now -lt $OtherCpu) { $calm++; continue }
        $calm = 0
        if (-not $told) { $told = $true; Write-Host ("Andere Programme belegen {0:0} % der CPU: warte vor {1}, bis es unter {2} % sind (hoechstens {3} min)" -f $now, $before, $OtherCpu, $OtherWaitMinutes) }
        if (((Get-Date) - $since).TotalMinutes -ge $OtherWaitMinutes) { Write-Host ("WARNUNG: andere Programme belegen weiter {0:0} % der CPU, Start trotzdem; rote Pruefungen sind dann wenig wert" -f $now); return }
    }
    if ($told) { Write-Host ("CPU wieder frei nach {0:0} min" -f ((Get-Date) - $since).TotalMinutes) }
}
# 0.52.1: room for one more test? Free share of CPU, RAM, GPU and GPU memory, averaged over the last 20 s.
$script:roomSamples = New-Object System.Collections.Generic.List[object]
$script:roomStart = [DateTime]::MinValue   # last test started
$script:roomSince = $null                  # waiting since, with nothing running
$script:roomTold = ''
$script:smi = Get-Command nvidia-smi -ErrorAction SilentlyContinue
function Add-RoomSample {
    $idle = [long]0; $kernel = [long]0; $user = [long]0
    $null = [GwCpu]::GetSystemTimes([ref]$idle, [ref]$kernel, [ref]$user)
    $os = Get-CimInstance Win32_OperatingSystem
    $gpu = 100.0; $vram = 100.0
    if ($script:smi) {
        try {
            $v = "$(& $script:smi --query-gpu=utilization.gpu,memory.used,memory.total --format=csv,noheader,nounits | Select-Object -First 1)" -split ','
            $gpu = 100.0 - [double]$v[0]; $vram = 100.0 - 100.0 * [double]$v[1] / [double]$v[2]
        } catch { }
    }
    $script:roomSamples.Add([pscustomobject]@{ At = Get-Date; Idle = $idle; All = ($kernel + $user); Ram = 100.0 * $os.FreePhysicalMemory / $os.TotalVisibleMemorySize; Gpu = $gpu; Vram = $vram })
    while ($script:roomSamples.Count -gt 2 -and ((Get-Date) - $script:roomSamples[1].At).TotalSeconds -gt 20) { $script:roomSamples.RemoveAt(0) }
}
function Test-Room([int]$busy) {
    if ($MinFree -le 0) { return $true }
    $last = if ($script:roomSamples.Count) { $script:roomSamples[$script:roomSamples.Count - 1].At } else { [DateTime]::MinValue }
    if (((Get-Date) - $last).TotalSeconds -ge 4) { Add-RoomSample }
    # The game started last has to show its load first.
    if ($script:roomSamples.Count -lt 3 -or ((Get-Date) - $script:roomStart).TotalSeconds -lt 20) { return $false }
    $a = $script:roomSamples[0]; $b = $script:roomSamples[$script:roomSamples.Count - 1]
    $free = [ordered]@{
        'CPU' = 100.0 * ($b.Idle - $a.Idle) / [Math]::Max([double]1, [double]($b.All - $a.All))
        'RAM' = $b.Ram
        'GPU' = ($script:roomSamples | Measure-Object Gpu -Average).Average
        'GPU-Speicher' = $b.Vram
    }
    $short = $free.GetEnumerator() | Sort-Object Value | Select-Object -First 1
    $need = $MinFree + $(if ($busy -gt 0) { 10 } else { 0 })
    if ($busy -gt 0) { $script:roomSince = $null } elseif (-not $script:roomSince) { $script:roomSince = Get-Date }
    $ok = $short.Value -ge $need
    if (-not $ok -and $busy -eq 0) {
        if ($script:roomTold -ne $short.Key) { $script:roomTold = $short.Key; Write-Host ("Nur {0:0} % {1} frei: warte mit dem naechsten Test auf {2} % (hoechstens {3} min)" -f $short.Value, $short.Key, $need, $OtherWaitMinutes) }
        if (((Get-Date) - $script:roomSince).TotalMinutes -ge $OtherWaitMinutes) { Write-Host 'WARNUNG: der PC bleibt belegt, Start trotzdem'; $ok = $true }
    }
    if ($ok) {
        $script:roomStart = Get-Date; $script:roomSince = $null; $script:roomTold = ''
        Write-Info ("room: {0}; running {1}" -f (($free.GetEnumerator() | ForEach-Object { '{0} {1:0} %' -f $_.Key, $_.Value }) -join ', '), $busy)
    }
    return $ok
}
$otherLoad = New-Object System.Collections.Generic.List[double] # one value per 5 s while the shards run
if (-not $RetryOf) { Wait-OtherCpu 'dem Testlauf' }

# ---------------------------------------------------------------- build once, copy per shard

$t0 = Get-Date
New-Item -ItemType Directory -Force $LogDir | Out-Null
$copies = @{ }
$i = 0
foreach ($s in $shards) { $i++; $copies[$s.Name] = Join-Path $WorkDir ('w{0:00}' -f $i) }
if ($RetryOf) {
    if (-not $DryRun -and -not $NoRetry) { foreach ($s in $shards) { if (-not (Test-Path (Join-Path $copies[$s.Name] 'project.godot'))) { throw "no copy $($copies[$s.Name]): the reruns need the worker copies of that run" } } }
} elseif (-not $SkipBuild) {
    Write-Info "build + import $Project"
    Push-Location $Project
    try {
        $build = & dotnet build 2>&1
        if ($LASTEXITCODE -ne 0) { $build | Select-Object -Last 20 | ForEach-Object { Write-Host $_ }; throw 'dotnet build failed' }
    } finally { Pop-Location }
    & $Godot --path $Project --import --headless *> (Join-Path $LogDir 'import.log')
    # Never copy run folders, earlier test folders or the work root itself (when it lies inside the project).
    # 0.43: nor agent/editor folders (.claude holds old agent worktrees, GBs), the editor part of .godot, the C# build
    # intermediates (the copies only run the built assemblies in .godot\mono\temp\bin), nor other worktrees or nested
    # projects lying in the project (a folder with its own .git file or project.godot).
    $xd = @('.git', '.claude', '.vs', '.vscode', '.idea', 'run', 'mprun', '__pycache__', 'screenshots', $WorkRoot,
        (Join-Path $Project '.godot\editor'), (Join-Path $Project '.godot\mono\temp\obj'), (Join-Path $Project 'obj')) +
        @(Get-ChildItem $Project -Directory -Force | Where-Object {
            $_.Name -match '^(run|mprun|ptest)' -or (Test-Path (Join-Path $_.FullName '.git')) -or (Test-Path (Join-Path $_.FullName 'project.godot'))
        } | ForEach-Object { $_.FullName })
    foreach ($s in $shards) {
        $d = $copies[$s.Name]
        robocopy $Project $d /MIR /MT:8 /XD $xd /XF *.tmp *.log /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "robocopy to $d failed ($LASTEXITCODE)" }
    }
    Write-Info ("{0:mm\:ss} {1} copies ready" -f ((Get-Date) - $t0), $shards.Count)
} else {
    foreach ($s in $shards) { if (-not (Test-Path (Join-Path $copies[$s.Name] 'project.godot'))) { throw "no copy $($copies[$s.Name]) (run once without -SkipBuild)" } }
}

# The windows of the tests open outside the screens and take no focus (override.cfg next to project.godot, only in the copies).
foreach ($s in $shards) { Copy-Item (Join-Path $PSScriptRoot 'test_window.cfg') (Join-Path $copies[$s.Name] 'override.cfg') -Force }

# ---------------------------------------------------------------- run the shards, at most $Load at the same time

function Q([string]$a) { if ($a -match '\s') { return '"' + $a + '"' } return $a }
# Starts one tour or mp_test process in a worker copy with an empty run folder.
function Start-TestProc([string]$kind, [string]$keys, [string]$copy, [string]$r, [int]$port, [string]$out, [string]$connection) {
    $err = $out -replace '\.log$', '.err.log'
    if (Test-Path $r) { Remove-Item $r -Recurse -Force }
    if ($kind -eq 'tour') {
        New-Item -ItemType Directory -Force (Join-Path $r 'shots'), (Join-Path $r 'saves') | Out-Null
        Set-Content (Join-Path $r 'settings.json') '{}'
        New-Item -ItemType File -Force (Join-Path $r '.gdignore') | Out-Null
        $a = @('--path', (Q $copy), '--', (Q "--shots=$r\shots"), (Q "--saves=$r\saves"), (Q "--settings=$r\settings.json"), "--tour-only=$keys")
        $p = Start-Process -FilePath $Godot -ArgumentList ($a -join ' ') -RedirectStandardOutput $out -RedirectStandardError $err -PassThru -NoNewWindow
    } else {
        $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Q (Join-Path $copy 'tools\mp_test.ps1')), '-RunDir', (Q $r), '-Strict',
            '-Only', $keys, '-PortBase', $port, '-NetTimeoutMs', $NetTimeoutMs, '-Connection', $connection, '-Godot', (Q $Godot))
        $p = Start-Process -FilePath 'powershell' -ArgumentList ($a -join ' ') -RedirectStandardOutput $out -RedirectStandardError $err -PassThru -NoNewWindow
    }
    $null = $p.Handle
    return $p
}
# The core tests; $build = $false reuses the assemblies the first start built.
function Start-CoreProc([string]$logName, [bool]$build) {
    $env:GW_CORETESTS_LOG = Join-Path $LogDir ($logName + '_full.log')
    # Beside the shards one process is enough; the rerun has the machine to itself: three parts take minutes instead of about 12.
    $env:CORETESTS_SHARDS = $(if ($build) { '1' } else { '3' })
    $a = 'run ' + $(if ($build) { '' } else { '--no-build ' }) + '--project ' + (Q (Join-Path $Project 'tools\CoreTests'))
    $p = Start-Process -FilePath 'dotnet' -ArgumentList $a -RedirectStandardOutput (Join-Path $LogDir "$logName.log") -RedirectStandardError (Join-Path $LogDir "$logName.err.log") -PassThru -NoNewWindow
    $null = $p.Handle
    return $p
}
function Get-LoadOf($r) { return $(if ($r.Shard.Kind -eq 'mp') { 2 } else { 1 }) }
function Stop-Tree([int]$id) { $ErrorActionPreference = 'Continue'; & taskkill /T /F /PID $id 2>&1 | Out-Null }
function Get-Commit {
    $ErrorActionPreference = 'Continue' # a project folder without git is fine
    $c = "$(& git -C $Project rev-parse --short HEAD 2>$null)".Trim()
    if ($c -and (& git -C $Project status --porcelain --untracked-files=no -- . ':!*.import' 2>$null)) { $c += '+' } # + = uncommitted changes
    return $c
}
$Commit = Get-Commit

$running = New-Object System.Collections.Generic.List[object]
$mpIndex = 0
$core = $null
if ($RetryOf) {
    # Evaluate the logs of a finished run again; nothing is started here.
    foreach ($s in $shards) {
        $row = "$($oldSummary | Where-Object { $_ -match ('^\s*' + $s.Name + '\s+(PASS|FAIL)\s') } | Select-Object -First 1)"
        $min = 0.0; if ($row -match '\s(PASS|FAIL)\s+\d+\s+\d+\s+([0-9.,]+)') { $min = [double]::Parse(($Matches[2] -replace ',', '.'), $Inv) }
        if ($s.Kind -eq 'mp') { $mpIndex++ }
        $running.Add([pscustomobject]@{ Shard = $s; Proc = $null; Out = (Join-Path $LogDir "$($s.Name).log"); Run = (Join-Path $copies[$s.Name] 'mprun'); Started = $t0; Minutes = $min; TimedOut = ($row -match 'timed out') })
    }
} else {
    # Logs of an earlier run with the same -Tag (-SkipBuild) must not count for this one.
    Get-ChildItem $LogDir -Filter 'R*.log' | Remove-Item -Force
    foreach ($s in $shards) {
        $r = Join-Path $copies[$s.Name] $(if ($s.Kind -eq 'tour') { 'run_tour' } else { 'mprun' })
        if ($s.Kind -eq 'mp') { $mpIndex++ }
        $running.Add([pscustomobject]@{ Shard = $s; Proc = $null; Out = (Join-Path $LogDir "$($s.Name).log"); Run = $r; Port = ($PortBase + 20 * $mpIndex); Started = $null; Minutes = 0.0; TimedOut = $false })
    }
    # The core tests run beside the shards.
    if (-not $SkipCore) { $core = Start-CoreProc 'core' $true }

    # Tour shards first, then the multiplayer parts, the longest first.
    $queue = New-Object System.Collections.Generic.List[object]
    foreach ($r in @($running | Where-Object { $_.Shard.Kind -eq 'tour' }) + @($running | Where-Object { $_.Shard.Kind -eq 'mp' } | Sort-Object { - $_.Shard.Est })) { $queue.Add($r) }
    $pending = New-Object System.Collections.Generic.List[object]
    $null = Measure-OtherCpu
    while ($queue.Count -gt 0 -or $pending.Count -gt 0) {
        while ($queue.Count -gt 0) {
            $r = $queue[0]; $used = 0
            foreach ($x in $pending) { $used += Get-LoadOf $x }
            if ($pending.Count -gt 0 -and $used + (Get-LoadOf $r) -gt $Load) { break }
            if (-not (Test-Room $pending.Count)) { break }
            $queue.RemoveAt(0)
            $r.Proc = Start-TestProc $r.Shard.Kind $r.Shard.Keys $copies[$r.Shard.Name] $r.Run $r.Port $r.Out $r.Shard.Connection
            $r.Started = Get-Date
            $pending.Add($r)
            Write-Info ("{0:mm\:ss} started {1}, log {2}" -f ((Get-Date) - $t0), $r.Shard.Name, $r.Out)
        }
        Start-Sleep -Seconds 5
        $now = Measure-OtherCpu; if ($null -ne $now) { $otherLoad.Add($now) }
        foreach ($r in $pending.ToArray()) {
            $age = ((Get-Date) - $r.Started).TotalMinutes
            if (-not $r.Proc.HasExited -and $age -gt $TimeoutMinutes) {
                Write-Info ("{0:mm\:ss} {1} still running after {2} min: stopped" -f ((Get-Date) - $t0), $r.Shard.Name, $TimeoutMinutes)
                Stop-Tree $r.Proc.Id
                $r.TimedOut = $true
            }
            if ($r.Proc.HasExited -or $r.TimedOut) {
                $r.Minutes = [Math]::Round($age, 1)
                $pending.Remove($r) | Out-Null
                Write-Info ("{0:mm\:ss} {1} finished after {2} min" -f ((Get-Date) - $t0), $r.Shard.Name, $r.Minutes)
            }
        }
    }
}

# ---------------------------------------------------------------- read the logs

function Read-Text([string]$path) { if (Test-Path $path) { return @(Get-Content $path -Encoding UTF8) } return @() }
function New-Result([string]$kind, [string]$keys, [bool]$timedOut) {
    return [pscustomobject]@{ Kind = $kind; Keys = $keys; TimedOut = $timedOut; Done = $false; Checks = 0; Failed = 0
        Red = @()          # failed checks: Target (tour step, mp check group, core test group), Name, Line
        Ok = @{ }          # tour: step -> passed checks; mp: group -> passed checks (results.txt)
        Total = @{ }       # the same with the failed ones
        Passed = @()       # mp: "[group] name: detail" of the passed checks (results.txt)
        Started = @(); Missing = @(); Last = ''; Exceptions = @(); Problems = @(); Times = ''; Connection = '' }
}
function Add-Count($table, [string]$k, [int]$n) { if ($table.ContainsKey($k)) { $table[$k] += $n } else { $table[$k] = $n } }

function Read-TourResult([string]$log, [string]$keys, [bool]$timedOut) {
    $res = New-Result 'tour' $keys $timedOut
    $text = @(Read-Text $log); $want = Split-Keys $keys
    $cur = if ($want -contains 'intro') { 'intro' } else { 'start' }
    $started = New-Object System.Collections.Generic.List[string]
    $walk = New-Object System.Collections.Generic.List[object]; $listed = New-Object System.Collections.Generic.List[object]
    $health = $null; $n = $text.Count
    for ($q = 0; $q -lt $n; $q++) {
        $l = $text[$q]
        if (-not $l.StartsWith('[auto]')) { continue }
        if ($l -match '^\[auto\] step ([a-z0-9]+)\s*$') { $cur = $Matches[1]; $started.Add($cur); continue }
        if ($l -match '^\[auto\] done') { $res.Done = $true; continue }
        if ($l -match '^\[auto\] tour time: ') { $res.Times = $l; continue }
        if ($l -match '^\[auto\] tour health: failed in ([^:]+): (.*)$') { $listed.Add([pscustomobject]@{ Target = $Matches[1]; Name = ''; Line = "$($Matches[1]): $($Matches[2])" }); continue }
        if ($l -match '^\[auto\] tour health: \d+ steps, (\d+) checks, (\d+) failed') { if (-not $health) { $health = $l; $res.Checks = [int]$Matches[1]; $res.Failed = [int]$Matches[2] }; continue }
        # Some messages span several lines (the next "[" starts a new one); the last ok= counts (TourHealth.cs).
        $msg = $l; while ($q + 1 -lt $n -and $text[$q + 1] -ne '' -and -not $text[$q + 1].StartsWith('[')) { $q++; $msg += ' ' + $text[$q].Trim() }
        if ($msg -cmatch '.*\bok=(True|False)\b') { $walk.Add([pscustomobject]@{ Target = $cur; Name = ''; Line = "${cur}: $msg"; Ok = ($Matches[1] -ceq 'True') }) }
    }
    $res.Started = $started.ToArray(); $res.Last = $cur
    $res.Missing = @($want | Where-Object { $_ -ne 'intro' -and -not $started.Contains($_) })
    if ($health) {
        $res.Red = $listed.ToArray()
        if ($health -match '\| per step: (.*)$') {
            foreach ($m in [regex]::Matches($Matches[1], '(\S+)=(\d+)/(\d+)')) { Add-Count $res.Ok $m.Groups[1].Value ([int]$m.Groups[2].Value); Add-Count $res.Total $m.Groups[1].Value ([int]$m.Groups[3].Value) }
        }
        if ($res.Red.Count -ne $res.Failed) { $res.Problems += "tour health zaehlt $($res.Failed) gescheiterte Pruefungen, im Log stehen $($res.Red.Count)" }
    } else {
        $res.Red = @($walk | Where-Object { -not $_.Ok }); $res.Checks = $walk.Count; $res.Failed = $res.Red.Count
        foreach ($w in $walk) { Add-Count $res.Total $w.Target 1; Add-Count $res.Ok $w.Target ([int]$w.Ok) }
        if ($res.Done) { $res.Problems += '"[auto] done" ohne "tour health"' }
    }
    if ($res.Done -and $res.Missing.Count) { $res.Problems += "fertig, aber diese Schritte liefen nicht: $($res.Missing -join ',')" }
    if ($res.Done -and $timedOut) { $res.Problems += 'nach "[auto] done" nicht beendet (Zeitgrenze)' }
    # Exceptions, with the step when its method (Main.TourSteps) stands in the stack below.
    $all = $text + @(Read-Text ($log -replace '\.log$', '.err.log'))
    $ex = New-Object System.Collections.Generic.List[object]
    for ($q = 0; $q -lt $all.Count; $q++) {
        if ($all[$q] -notmatch 'Unhandled exception|^\s*System\.[A-Za-z.]*Exception|\[auto\] failed') { continue }
        $line = $all[$q].Trim(); $step = ''
        for ($w = $q; $w -lt [Math]::Min($all.Count, $q + 60) -and -not $step; $w++) {
            if ($w -gt $q -and $all[$w] -match 'Unhandled exception|^\s*System\.[A-Za-z.]*Exception|\[auto\] failed') { break }
            foreach ($m in [regex]::Matches($all[$w], '\bMain\.<?(Tour\w+)')) { if ($tourMethods.ContainsKey($m.Groups[1].Value)) { $step = $tourMethods[$m.Groups[1].Value]; break } }
        }
        $ex.Add([pscustomobject]@{ Target = $step; Line = $line })
    }
    $res.Exceptions = $ex.ToArray()
    return $res
}

function Read-MpResult([string]$log, [string]$keys, [bool]$timedOut, [string]$run, $exit) {
    $res = New-Result 'mp' $keys $timedOut
    $text = @(Read-Text $log)
    $sum = $text | Where-Object { $_ -match '(\d+) checks, (\d+) failed; needs-rules checks failed: (\d+)' } | Select-Object -Last 1
    if ($sum) { $null = $sum -match '(\d+) checks, (\d+) failed'; $res.Checks = [int]$Matches[1]; $res.Failed = [int]$Matches[2]; $res.Done = $true }
    $res.Red = @(foreach ($l in $text) {
        if ($l -cnotmatch '^FAIL ') { continue }
        if ($l -cmatch '^FAIL \[([^\]]+)\] (.*)$') {
            $g = $Matches[1]; $rest = $Matches[2]
            # One line for all checks of a group that did not run because a game was missing.
            if ($rest -cmatch '^(\d+) checks not run because ') { [pscustomobject]@{ Target = $g; Name = ''; Line = $l; N = [int]$Matches[1]; NotRun = $true }; continue }
            $cut = $rest.IndexOf(': [mp]'); if ($cut -lt 0) { $cut = $rest.IndexOf(': ') }
            [pscustomobject]@{ Target = $g; Name = "[$g] " + $(if ($cut -gt 0) { $rest.Substring(0, $cut) } else { $rest.TrimEnd(':', ' ') }); Line = $l; N = 1; NotRun = $false }
        } else { [pscustomobject]@{ Target = ''; Name = ''; Line = $l; N = 1; NotRun = $false } }
    })
    $listed = [int]($res.Red | Measure-Object N -Sum).Sum
    if ($sum -and $listed -ne $res.Failed) { $res.Problems += "mp_test zaehlt $($res.Failed) gescheiterte Pruefungen, im Log stehen $listed" }
    if ($sum -and $timedOut) { $res.Problems += 'nach der Zusammenfassung nicht beendet (Zeitgrenze)' }
    elseif ($sum -and $res.Failed -eq 0 -and $null -ne $exit -and $exit -ne 0) { $res.Problems += "keine gescheiterte Pruefung, aber Exitcode $exit" }
    # results.txt of the run: which checks passed.
    if ($sum -and $run) {
        $pass = New-Object System.Collections.Generic.List[string]
        foreach ($l in @(Read-Text (Join-Path $run 'results.txt'))) {
            if ($l -cmatch '^(PASS|FAIL) \[([^\]]+)\]') { Add-Count $res.Total $Matches[2] 1; if ($Matches[1] -ceq 'PASS') { Add-Count $res.Ok $Matches[2] 1; $pass.Add($l.Substring(5)) } }
        }
        $res.Passed = $pass.ToArray()
    }
    return $res
}

function Read-CoreResult([string]$log, $exit) {
    $res = New-Result 'core' '' $false
    $lines = @(Read-Text $log | Where-Object { $_.Trim() })
    $res.Last = "$($lines | Select-Object -Last 1)"
    $counted = 0; $bad = $false
    foreach ($l in $lines) {
        if ($l -match '^(\d+) von (\d+) Core-Tests gescheitert') { $counted += [int]$Matches[1]; $res.Checks += [int]$Matches[2]; $bad = $true }
        elseif ($l -match '^ALLES OK \((\d+) Core-Tests\)') { $res.Checks += [int]$Matches[1]; $res.Done = $true }
    }
    if ($bad) { $res.Done = $true }
    $res.Red = @($lines | Where-Object { $_ -cmatch '^FAIL ' } | ForEach-Object { [pscustomobject]@{ Target = (($_ -replace '^FAIL ', '') -replace ':.*$', ''); Name = ''; Line = $_ } })
    $res.Failed = $res.Red.Count
    if ($bad -and $counted -ne $res.Failed) { $res.Problems += "Core-Tests zaehlen $counted gescheiterte, im Log stehen $($res.Failed)" }
    # No result line (build error, crash): one entry with the last lines.
    $isRed = if ($null -ne $exit) { $exit -ne 0 } else { $res.Last -notmatch '^ALLES OK \(' }
    if ($isRed -and $res.Failed -eq 0) { $res.Done = $false; $res.Failed = 1; $res.Red = @([pscustomobject]@{ Target = 'core'; Name = ''; Line = "$($lines | Select-Object -Last 3)" }) }
    return $res
}

# ---------------------------------------------------------------- reruns: what failed, what to run for it

$units = New-Object System.Collections.Generic.List[object]   # one rerun each
$real = New-Object System.Collections.Generic.List[string]    # lines that make the run red
$flaky = New-Object System.Collections.Generic.List[object]   # red once, green alone
$measured = @{ }

# Keys of the lone rerun of a tour step ('' = unknown step).
function Get-TourRetryKeys([string]$step) {
    if ($step -eq 'intro' -or $step -eq 'outro') { return 'intro' }
    if ($step -eq 'start') { return 'workers' }
    if (-not $tourIndex.ContainsKey($step)) { return '' }
    if ($step -eq 'village') { return 'workers,village' }
    # Steps before "workers" build on each other (building -> stations -> levels ...): with the ones before.
    if ($tourIndex[$step] -lt $iWorkers) { return ((Complete-TourShard $tourKeys[0..$tourIndex[$step]]) -join ',') }
    return ((Complete-TourShard @($step)) -join ',')
}
# Keys of the lone rerun of an mp check group ('' = connection, sync, log checks: they belong to no key).
function Get-MpRetryKeys([string]$group, [string]$shardKeys) {
    if (-not $mpGroupKeys.ContainsKey($group)) { return '' }
    $k = @($mpGroupKeys[$group]) + @($mpGroupKeys.Values | Where-Object { $_.Count -gt 1 -and @($_ | Where-Object { $mpGroupKeys[$group] -contains $_ }).Count } | ForEach-Object { $_ })
    return (@(Split-Keys $shardKeys | Where-Object { $k -contains $_ }) -join ',')
}
# Before: the keys that ran before the red one in its shard.
function Get-Before([string]$kind, [string]$shardKeys, [string]$key) {
    if ($kind -ne 'tour') { return $shardKeys }
    $k = Split-Keys $shardKeys; $at = [array]::IndexOf($k, $key)
    if ($key -eq 'start' -or $key -eq 'intro' -or $at -eq 0) { return '' }
    if ($at -lt 0) { return $shardKeys }
    return ($k[0..($at - 1)] -join ',')
}
# What: red (failed check), exception, abort (shard ended in this step), noresult (mp shard without summary), notrun (steps
# behind an abort), blocked (mp checks of a key that did not run because a game was missing). Whole: the unit reruns more than one key, so its other results are first results, not extras.
function Add-Finding([string]$kind, [string]$what, [string]$key, [string]$runKeys, [string]$shard, [string]$line, $first, [bool]$whole, $item, [string]$connection) {
    $u = $units | Where-Object { $_.Kind -eq $kind -and $_.Keys -eq $runKeys } | Select-Object -First 1
    if (-not $u) {
        $u = [pscustomobject]@{ Name = ('R{0:00}' -f ($units.Count + 1)); Kind = $kind; Keys = $runKeys; Connection = $(if ($kind -eq 'mp') { 'short' } else { '' }); Whole = $false; Findings = (New-Object System.Collections.Generic.List[object]); Result = $null; Minutes = 0.0; Read = $false }
        $units.Add($u)
    }
    if ($whole) { $u.Whole = $true }
    if ($connection -eq 'full' -and -not $u.Read) { $u.Connection = 'full' } # a red connection check only runs again with all of them
    $u.Findings.Add([pscustomobject]@{ What = $what; Key = $key; Shard = $shard; Line = $line; First = $first; Before = (Get-Before $kind $first.Keys $key); Item = $item })
}
# Turns the result of a shard (or of a rerun with several keys, $from) into findings. Nothing red may be left out here.
function Add-Findings([string]$shard, $res, $from) {
    foreach ($p in $res.Problems) { $real.Add("[$shard] $p") }
    if ($res.Kind -eq 'tour') {
        foreach ($i in $res.Red) {
            $k = Get-TourRetryKeys $i.Target
            if ($k) { Add-Finding 'tour' 'red' $i.Target $k $shard $i.Line $res $false $i } else { $real.Add("[$shard] kein bekannter Schritt: $($i.Line)") }
        }
        if (-not $res.Done) {
            $why = if ($res.TimedOut) { 'Zeitgrenze' } elseif ($res.Exceptions.Count) { $res.Exceptions[0].Line } else { 'kein "[auto] done"' }
            $k = Get-TourRetryKeys $res.Last
            if ($k) { Add-Finding 'tour' 'abort' $res.Last $k $shard "Abbruch in $($res.Last): $why" $res $false $null } else { $real.Add("[$shard] Abbruch in $($res.Last): $why") }
            $rest = @($res.Missing); if ((Split-Keys $res.Keys) -contains 'intro') { $rest = @('intro') + $rest } # the end of the full tour never ran either
            if ($rest.Count) {
                $line = "nicht gelaufen (Abbruch in $($res.Last)): $($rest -join ',')"
                if ($from) { $real.Add("[$shard] auch im Nachlauf $line") } else { Add-Finding 'tour' 'notrun' '' ((Complete-TourShard $rest) -join ',') $shard $line $res $true $null }
            }
        } else {
            foreach ($e in $res.Exceptions) {
                $k = if ($e.Target) { Get-TourRetryKeys $e.Target } else { '' }
                if ($k) { Add-Finding 'tour' 'exception' $e.Target $k $shard "exception in $($e.Target): $($e.Line)" $res $false $null }
                else { Add-Finding 'tour' 'exception' "exception($shard)" $res.Keys $shard "exception: $($e.Line)" $res $true $null }
            }
        }
    } elseif ($res.Kind -eq 'mp') {
        # Checks that did not run: once the keys of the shard when the connection part is red too, else only their own keys.
        $blocked = @($res.Red | Where-Object { $_.NotRun -and (Get-MpRetryKeys $_.Target $res.Keys) })
        $blockedKeys = $res.Keys
        if (-not @($res.Red | Where-Object { $_.Target -and -not (Get-MpRetryKeys $_.Target $res.Keys) }).Count) {
            $bk = @($blocked | ForEach-Object { Split-Keys (Get-MpRetryKeys $_.Target $res.Keys) }); $blockedKeys = @(Split-Keys $res.Keys | Where-Object { $bk -contains $_ }) -join ','
        }
        foreach ($i in $res.Red) {
            if (-not $i.Target) { $real.Add("[$shard] $($i.Line)"); continue }
            $k = Get-MpRetryKeys $i.Target $res.Keys
            if ($k -and $i.NotRun) {
                if ($from) { $real.Add("[$shard] auch im Nachlauf: $($i.Line)") } else { Add-Finding 'mp' 'blocked' $i.Target $blockedKeys $shard $i.Line $res $true $i }
            } elseif ($k) { Add-Finding 'mp' 'red' $i.Target $k $shard $i.Line $res $false $i }
            else { Add-Finding 'mp' 'red' $i.Target $res.Keys $shard $i.Line $res $true $i 'full' }
        }
        if (-not $res.Done) { Add-Finding 'mp' 'noresult' "ohne Ergebnis($shard)" $res.Keys $shard ('mp_test.ps1 ohne Zusammenfassung' + $(if ($res.TimedOut) { ' (Zeitgrenze)' } else { '' }) + $(if ($res.Last) { ": $($res.Last)" } else { '' })) $res $true $null $res.Connection }
    } else {
        foreach ($i in $res.Red) { Add-Finding 'core' 'red' $i.Target '' $shard $i.Line $res $false $i }
    }
}

# Why a rerun does not clear its findings (nothing = green alone). Green needs proof: the red check really ran and passed.
function Get-Reasons($u, $f) {
    $r = $u.Result
    if ($f.What -eq 'notrun') { return @() } # its results became findings of their own (Add-Findings)
    $why = @($r.Problems)
    if ($r.TimedOut) { $why += "Zeitgrenze ($($r.Last))" } elseif (-not $r.Done) { $why += "kein Ergebnis ($($r.Last))" }
    foreach ($e in $r.Exceptions) { $why += "exception: $($e.Line)" }
    if ($u.Kind -eq 'core') {
        foreach ($i in $r.Red) { if ($i.Target -eq $f.Key -or $f.Key -eq 'core') { $why += $i.Line } }
        if ($r.Checks -lt $f.First.Checks) { $why += "nur $($r.Checks) statt $($f.First.Checks) Core-Tests" }
        return $why
    }
    if ($f.What -eq 'noresult' -or $f.Key -like 'exception(*') { return $why }
    foreach ($i in $r.Red) { if ($i.Target -eq $f.Key) { $why += $i.Line } }
    if ($why.Count) { return $why }
    $ok = [int]$r.Ok[$f.Key]
    if ($u.Kind -eq 'tour') {
        if ($r.Started -notcontains $f.Key -and @('start', 'intro', 'outro') -notcontains $f.Key) { return @('der Schritt lief im Nachlauf nicht') }
        # A step that gives up early prints fewer checks: that proves nothing.
        $need = [Math]::Max([int]$f.First.Ok[$f.Key], [int]($f.What -eq 'red'))
        if ($ok -lt $need) { return @("im Nachlauf nur $ok gruene Pruefungen, im Volltest $need") }
    } else {
        $same = @($r.Passed | Where-Object { $_.StartsWith($f.Item.Name + ':', [StringComparison]::Ordinal) }).Count
        # Some checks have another name when they fail ("...: no line"): then the group must have as many passed checks as it had checks.
        if (-not $same -and $ok -lt [Math]::Max([int]$f.Item.N, [int]$f.First.Total[$f.Key])) { return @("die Pruefung lief im Nachlauf nicht ($ok gruene in [$($f.Key)])") }
    }
    return @()
}

$rows = foreach ($r in $running) {
    $s = $r.Shard
    if ($s.Kind -eq 'tour') {
        $res = Read-TourResult $r.Out $s.Keys $r.TimedOut
        foreach ($m in [regex]::Matches(($res.Times -replace '^.*tour time: ', ''), '([a-z0-9]+)=([0-9.]+)')) { $measured[$m.Groups[1].Value] = [double]::Parse($m.Groups[2].Value, $Inv) }
        $note = @(); if (-not $res.Done) { $note += "no [auto] done (in $($res.Last))" }; if ($res.Exceptions.Count) { $note += "$($res.Exceptions.Count) exception lines" }
    } else {
        $res = Read-MpResult $r.Out $s.Keys $r.TimedOut $r.Run $(if ($r.Proc) { $r.Proc.ExitCode } else { $null })
        $res.Connection = $s.Connection
        if (-not $res.Done) { $res.Last = (@(Read-Text ($r.Out -replace '\.log$', '.err.log') | Where-Object { $_.Trim() } | Select-Object -First 4) -join ' ') }
        $note = @(); if (-not $res.Done) { $note += 'no summary line' }
    }
    if ($r.TimedOut) { $note += 'timed out' }
    $before = $real.Count + ($units | ForEach-Object { $_.Findings.Count } | Measure-Object -Sum).Sum
    Add-Findings $s.Name $res $null
    $found = $real.Count + ($units | ForEach-Object { $_.Findings.Count } | Measure-Object -Sum).Sum - $before
    $pass = $res.Done -and $res.Failed -eq 0 -and $res.Exceptions.Count -eq 0 -and $res.Problems.Count -eq 0 -and -not $r.TimedOut
    if (-not $pass -and $found -eq 0) { $real.Add("[$($s.Name)] gescheitert ohne zuordenbare Zeile, siehe $($r.Out)") }
    [pscustomobject]@{ Shard = $s.Name; Result = $(if ($pass) { 'PASS' } else { 'FAIL' }); Checks = $res.Checks; Failed = $res.Failed; Min = $r.Minutes; Note = ($note -join ', '); Keys = $s.Keys; Dead = (-not $res.Done) }
}
$coreText = 'nicht gelaufen'; $coreBuilt = $false
$coreExit = $null; $coreLog = Join-Path $LogDir 'core.log'
if ($core) {
    if (-not $core.WaitForExit($TimeoutMinutes * 60000)) { Stop-Tree $core.Id; $null = $core.WaitForExit(10000) }
    $coreExit = $core.ExitCode
}
if ($core -or ($RetryOf -and -not $SkipCore -and (Test-Path $coreLog))) {
    $res = Read-CoreResult $coreLog $coreExit
    $coreText = $res.Last; $coreBuilt = $res.Done -and -not $RetryOf
    Add-Findings 'core' $res $null
}

# ---------------------------------------------------------------- reruns: each red key once, alone

function Read-UnitResult($u, [bool]$timedOut, $exit) {
    $log = Join-Path $LogDir "$($u.Name).log"
    if ($u.Kind -eq 'tour') { $u.Result = Read-TourResult $log $u.Keys $timedOut }
    elseif ($u.Kind -eq 'mp') {
        $u.Result = Read-MpResult $log $u.Keys $timedOut (Join-Path $WorkDir "retry\$($u.Name)") $exit
        $u.Result.Connection = $u.Connection
        if (-not $u.Result.Done) { $u.Result.Last = (@(Read-Text ($log -replace '\.log$', '.err.log') | Where-Object { $_.Trim() } | Select-Object -First 2) -join ' ') }
    } else { $u.Result = Read-CoreResult $log $exit; $u.Result.TimedOut = $timedOut }
}
function Get-UnitTitle($u) { return $(if ($u.Kind -eq 'core') { 'CoreTests' } else { "$($u.Kind) $(if ($u.Connection -eq 'full') { '[full] ' })$($u.Keys)" }) }
# Runs the units, at most $RetryParallel at a time; every place has its own worker copy and port range.
function Invoke-Units($todo) {
    $copyList = @($shards | ForEach-Object { $copies[$_.Name] } | Where-Object { Test-Path (Join-Path $_ 'project.godot') })
    if ($copyList.Count -eq 0 -and @($todo | Where-Object { $_.Kind -ne 'core' }).Count) { throw "no worker copies in $WorkDir" }
    $queue = New-Object System.Collections.Generic.Queue[object]
    foreach ($u in $todo) { if ($u.Kind -ne 'core') { $queue.Enqueue($u) } }
    # The core tests have time limits of their own: last, with nothing beside them.
    $coreUnits = @($todo | Where-Object { $_.Kind -eq 'core' })
    $places = @(1..([Math]::Max(1, [Math]::Min($RetryParallel, $copyList.Count))) | ForEach-Object { [pscustomobject]@{ Nr = $_; Unit = $null; Proc = $null; Started = $null } })
    while ($true) {
        foreach ($p in $places) {
            if ($p.Unit) {
                $age = ((Get-Date) - $p.Started).TotalMinutes; $late = $false
                if (-not $p.Proc.HasExited) { if ($age -le $TimeoutMinutes) { continue }; Stop-Tree $p.Proc.Id; $null = $p.Proc.WaitForExit(10000); $late = $true }
                $p.Unit.Minutes = [Math]::Round($age, 1)
                Read-UnitResult $p.Unit $late $(if ($late) { $null } else { $p.Proc.ExitCode })
                Write-Info ("{0:mm\:ss} {1} finished after {2} min" -f ((Get-Date) - $t0), $p.Unit.Name, $p.Unit.Minutes)
                $p.Unit = $null
            }
            $busy = @($places | Where-Object { $_.Unit }).Count
            $next = $null
            if (($queue.Count -or ($busy -eq 0 -and $coreUnits.Count)) -and -not (Test-Room $busy)) { continue }
            if ($queue.Count) { $next = $queue.Dequeue() } elseif ($busy -eq 0 -and $coreUnits.Count) { $next = $coreUnits[0]; $coreUnits = @() }
            if (-not $next) { continue }
            Write-Info ("{0:mm\:ss} {1} alone: {2}" -f ((Get-Date) - $t0), $next.Name, (Get-UnitTitle $next))
            if ($next.Kind -eq 'core') { $p.Proc = Start-CoreProc $next.Name (-not $coreBuilt) }
            else { $p.Proc = Start-TestProc $next.Kind $next.Keys $copyList[$p.Nr - 1] (Join-Path $WorkDir "retry\$($next.Name)") ($PortBase + 20 * ($mpIndex + $p.Nr)) (Join-Path $LogDir "$($next.Name).log") $next.Connection }
            $p.Started = Get-Date; $p.Unit = $next
        }
        if (@($places | Where-Object { $_.Unit }).Count -eq 0 -and $queue.Count -eq 0 -and $coreUnits.Count -eq 0) { break }
        Start-Sleep -Seconds 2
    }
}

$redUnits = @($units | Where-Object { @($_.Findings | Where-Object { $_.What -ne 'notrun' }).Count })
$dead = @($rows | Where-Object { $_.Dead }).Count
$skip = ''; $broken = $false
if ($units.Count) {
    if ($NoRetry) { $skip = 'kein Nachlauf (-NoRetry)' }
    elseif ($redUnits.Count -gt $RetryMaxKeys) { $broken = $true; $skip = "kein Nachlauf: $($redUnits.Count) rote Schluessel (Grenze $RetryMaxKeys)" }
    elseif ($dead -ge 2 -and $dead * 2 -gt @($rows).Count) { $broken = $true; $skip = "kein Nachlauf: $dead von $(@($rows).Count) Teilen brachen ab" }
    if ($broken) { $skip += '. Hier ist etwas Grundlegendes kaputt: erst das beheben.' }
}
if ($units.Count -and -not $skip) {
    if (-not $DryRun -and (Test-Path (Join-Path $WorkDir 'retry'))) { Remove-Item (Join-Path $WorkDir 'retry') -Recurse -Force }
    while ($true) {
        $todo = @($units | Where-Object { -not $_.Read })
        if ($todo.Count -eq 0) { break }
        if ($DryRun) { foreach ($u in $todo) { if (Test-Path (Join-Path $LogDir "$($u.Name).log")) { Read-UnitResult $u $false $null } } }
        else { Wait-OtherCpu 'dem Nachlauf'; Invoke-Units $todo }
        foreach ($u in $todo) {
            $u.Read = $true
            if (-not $u.Result) { continue }
            # Red checks beside the ones this rerun was for.
            $own = @($u.Findings | Where-Object { @('notrun', 'blocked') -notcontains $_.What } | ForEach-Object { $_.Key })
            if ($u.Whole) {
                $new = $u.Result.PSObject.Copy(); $new.Problems = @(); $new.Red = @($u.Result.Red | Where-Object { $own -notcontains $_.Target })
                # Problems and exceptions already make its own findings red (Get-Reasons).
                if ($own.Count) { $new.Exceptions = @() } else { foreach ($x in $u.Result.Problems) { $real.Add("[$($u.Name)] $x") } }
                Add-Findings $u.Name $new $u
            } else {
                foreach ($i in $u.Result.Red) { if ($own -notcontains $i.Target) { $flaky.Add([pscustomobject]@{ Kind = $u.Kind; Key = $i.Target; Shard = $u.Name; Before = (Get-Before $u.Kind $u.Keys $i.Target); Line = "(nur im Nachlauf von $($own -join ',')) $($i.Line)"; Extra = $true }) } }
            }
        }
    }
}

# ---------------------------------------------------------------- decision

$open = 0; $retryRows = @(); $caughtUp = @()
foreach ($u in $units) {
    $unitRed = $false
    foreach ($f in $u.Findings) {
        if (-not $u.Result) {
            if ($DryRun -and -not $skip) { $open++ } else { $real.Add("[$($f.Shard)] $($f.Line)") }
            continue
        }
        if ($f.What -eq 'notrun') { $caughtUp += "[$($f.Shard)] $($f.Line) -> nachgeholt in $($u.Name)"; continue }
        if ($f.What -eq 'blocked') {
            # Red or missing again: that is a finding of its own (Add-Findings). Else the group must really have been checked now.
            if (-not $u.Result.Done -or @($u.Result.Red | Where-Object { $_.Target -eq $f.Key }).Count) { continue }
            if ([int]$u.Result.Ok[$f.Key] -lt [Math]::Max([int]$f.Item.N, [int]$f.First.Total[$f.Key])) { $unitRed = $true; $real.Add("[$($f.Shard)] $($f.Line)"); $real.Add("    im Nachlauf $($u.Name) nur $([int]$u.Result.Ok[$f.Key]) gruene Pruefungen in [$($f.Key)]"); continue }
            $caughtUp += "[$($f.Shard)] $($f.Line) -> nachgeholt in $($u.Name)"
            # The missing game itself is the flaky thing; without a line about it the group is.
            if (-not @($units | ForEach-Object { $_.Findings } | Where-Object { $_.Shard -eq $f.Shard -and $_.What -ne 'blocked' }).Count) { $flaky.Add([pscustomobject]@{ Kind = 'mp'; Key = $f.Key; Shard = $f.Shard; Before = $f.Before; Line = $f.Line; Extra = $false }) }
            continue
        }
        $why = @(Get-Reasons $u $f)
        if ($why.Count) { $unitRed = $true; $real.Add("[$($f.Shard)] $($f.Line)"); $real.Add("    allein wieder rot ($($u.Name)): $($why[0])$(if ($why.Count -gt 1) { " (+$($why.Count - 1))" })") }
        else { $flaky.Add([pscustomobject]@{ Kind = $u.Kind; Key = $f.Key; Shard = $f.Shard; Before = $f.Before; Line = $f.Line; Extra = $false }) }
    }
    if ($u.Result) { $retryRows += [pscustomobject]@{ Rerun = $u.Name; Result = $(if ($unitRed) { 'RED AGAIN' } elseif ($u.Result.Failed -or -not $u.Result.Done) { 'SEE BELOW' } else { 'GREEN' }); Checks = $u.Result.Checks; Failed = $u.Result.Failed; Min = $u.Minutes; What = (Get-UnitTitle $u) } }
}
# A check that is also red for good, or that a finding already lists, is no extra.
$known = @($flaky | Where-Object { -not $_.Extra } | ForEach-Object { "$($_.Kind) $($_.Key)" }) + @($units | ForEach-Object { $k = $_.Kind; $_.Findings | ForEach-Object { "$k $($_.Key)" } })
$flakyKeys = @($flaky | Where-Object { -not $_.Extra -or $known -notcontains "$($_.Kind) $($_.Key)" } | Group-Object { "$($_.Kind) $($_.Key)" } | ForEach-Object {
    [pscustomobject]@{ Kind = $_.Group[0].Kind; Key = $_.Group[0].Key; Shard = $_.Group[0].Shard; Before = $_.Group[0].Before; Lines = @($_.Group | ForEach-Object { $_.Line }); Count = 1 } })

# <WorkRoot>\flaky.json: every flaky key of every run (one entry per run and key), so repeats show.
function Update-FlakyList {
    $file = Join-Path $WorkRoot 'flaky.json'
    $mutex = New-Object System.Threading.Mutex($false, 'Local\gw_flaky_json'); $held = $false
    try {
        try { $held = $mutex.WaitOne(30000) } catch [System.Threading.AbandonedMutexException] { $held = $true }
        $list = @()
        if (Test-Path $file) {
            try { $j = [IO.File]::ReadAllText($file) | ConvertFrom-Json; $list = @($j | Where-Object { $_ }) }
            catch { Write-Host "flaky.json war unlesbar, umbenannt"; if (-not $DryRun) { Move-Item $file ($file + '.' + (Get-Date -Format 'yyyyMMdd_HHmmss') + '.bad') } }
        }
        foreach ($k in $flakyKeys) {
            $k.Count = 1 + @($list | Where-Object { $_.kind -eq $k.Kind -and $_.key -eq $k.Key }).Count
            $list += [pscustomobject][ordered]@{ key = $k.Key; kind = $k.Kind; count = $k.Count; date = (Get-Date -Format 'yyyy-MM-dd HH:mm'); commit = $Commit; tag = $Tag; shard = $k.Shard; before = $k.Before; line = $k.Lines[0]; more = @($k.Lines | Select-Object -Skip 1) }
        }
        if (-not $DryRun -and $flakyKeys.Count) { [IO.File]::WriteAllText($file, (ConvertTo-Json -InputObject @($list) -Depth 4)) }
    } finally { if ($held) { $mutex.ReleaseMutex() }; $mutex.Dispose() }
}
if ($flakyKeys.Count) { Update-FlakyList }

$exitCode = if ($real.Count -or $open) { 1 } elseif ($flakyKeys.Count) { 2 } else { 0 }
if (@($rows | Where-Object { $_.Result -ne 'PASS' }).Count -and $exitCode -eq 0 -and -not $open) { $exitCode = 1; $real.Add('ein Teil ist rot, aber nichts davon wurde ausgewertet') }

# ---------------------------------------------------------------- summary

$report = New-Object System.Collections.Generic.List[string]
# Whole lines, wrapped at 150 characters (continuation lines indented), so nothing is cut off.
function Add-Wrapped([string]$l) {
    $rest = $l; $first = $true
    while ($rest.Length -gt 0) {
        $n = [Math]::Min(150, $rest.Length)
        if ($n -lt $rest.Length) { $sp = $rest.LastIndexOf(' ', $n - 1, $n); if ($sp -gt 60) { $n = $sp + 1 } }
        $report.Add($(if ($first) { '  ' } else { '      ' }) + $rest.Substring(0, $n).TrimEnd())
        $rest = $rest.Substring($n); $first = $false
    }
}
$report.Add(($rows | Format-Table Shard, Result, Checks, Failed, Min, Note -AutoSize | Out-String -Width 200).TrimEnd())
$tr = @($rows | Where-Object { $_.Shard -like 'T*' }); $mr = @($rows | Where-Object { $_.Shard -like 'M*' })
if ($tr.Count) { $report.Add(("tour: {0} checks, {1} failed in {2} shards" -f ($tr | Measure-Object Checks -Sum).Sum, ($tr | Measure-Object Failed -Sum).Sum, $tr.Count)) }
if ($mr.Count) { $report.Add(("mp:   {0} checks, {1} failed in {2} shards (connection checks: all in one shard, the others only what their keys need)" -f ($mr | Measure-Object Checks -Sum).Sum, ($mr | Measure-Object Failed -Sum).Sum, $mr.Count)) }
if ($mr.Count) { $report.Add('connection checks: ' + (@($shards | Where-Object { $_.Kind -eq 'mp' } | ForEach-Object { "$($_.Name) $($_.Connection)" }) -join ', ')) }
$report.Add("core: $coreText")
if ($retryRows.Count) { $report.Add('reruns (each red key once, alone):'); $report.Add(($retryRows | Format-Table Rerun, Result, Checks, Failed, Min, What -AutoSize | Out-String -Width 300).Trim("`r", "`n")) }
# Godot itself died before the game's first line and mp_test started it once more: no failed check, but it is shown.
$startCrashes = @(Get-ChildItem $LogDir -Filter '*.log' | Where-Object { $_.Name -notlike '*.err.log' } | ForEach-Object {
    $n = $_.BaseName; Select-String -LiteralPath $_.FullName -Pattern '^START CRASH ' | ForEach-Object { "[$n] $($_.Line)" } } | Select-Object -Unique)
foreach ($l in $startCrashes) { Add-Wrapped $l }
foreach ($l in $caughtUp) { Add-Wrapped $l }
if ($skip) { $report.Add($skip) }
$loadText = ''
if ($otherLoad.Count) {
    $busy = 100.0 * @($otherLoad | Where-Object { $_ -ge 40 }).Count / $otherLoad.Count
    $loadText = "andere Programme: im Mittel {0:0} % der CPU, {1:0} % der Zeit ueber 40 %" -f ($otherLoad | Measure-Object -Average).Average, $busy
    if ($busy -ge 10) { $loadText = "WARNUNG: $loadText; die Tests liefen gebremst, rote Pruefungen koennen daher kommen" }
    $report.Add($loadText)
}
$flakyHead = "WACKELIG: $($flakyKeys.Count) Schluessel rot im Volltest, allein gruen. Das ist KEIN sauberer Durchlauf (Exit 2)."
if ($flakyKeys.Count) {
    $report.Add($(if ($real.Count) { $flakyHead -replace ' \(Exit 2\)', '' } else { $flakyHead }))
    foreach ($k in $flakyKeys) { Add-Wrapped ("[{0}] {1} {2}, {3}. Mal, davor: {4}" -f $k.Shard, $k.Kind, $k.Key, $k.Count, $(if ($k.Before) { $k.Before } else { '-' })); foreach ($l in $k.Lines) { Add-Wrapped "    $l" } }
}
if ($real.Count) { $report.Add('failed lines:'); foreach ($l in $real) { Add-Wrapped $l } }
$report.Add(("total {0:0.0} min (wall), {1}; shards: {2}; logs {3}" -f ((Get-Date) - $t0).TotalMinutes, $(if ($exitCode -eq 1) { 'FAILURES' } elseif ($exitCode -eq 2) { 'FLAKY' } else { 'ALL PASSED' }), (($rows | ForEach-Object { "$($_.Shard)=$($_.Keys)" }) -join ' | '), $LogDir))
if ($DryRun) {
    foreach ($u in $units) { Write-Host ("{0} {1}: {2}" -f $u.Name, (Get-UnitTitle $u), (@($u.Findings | ForEach-Object { "$($_.Shard) $($_.What) $($_.Key)" } | Select-Object -Unique) -join '; ')) }
    Write-Host ("Nachlaeufe {0}, {1} Befunde noch ohne Nachlauf-Log; Exit {2}" -f $units.Count, $open, $(if ($open -and -not $real.Count) { 'offen' } else { $exitCode }))
}
if (-not ($ShowAll -or $DryRun)) { foreach ($l in $startCrashes) { Write-Host $l } }
if ($ShowAll -or $DryRun) { $report | ForEach-Object { Write-Host $_ } }
elseif ($exitCode -eq 0 -and $caughtUp.Count -eq 0) { Write-Host ("ALLES OK ({0} Pruefungen, {1}, {2:0} min)" -f ($rows | Measure-Object Checks -Sum).Sum, $coreText, ((Get-Date) - $t0).TotalMinutes) }
else {
    # Only what failed, one line each, cut at 300 characters (whole lines: summary.txt).
    function Write-Cut([string]$l) { Write-Host $(if ($l.Length -gt 300) { $l.Substring(0, 300) + ' ...' } else { $l }) }
    if ($skip) { Write-Host $skip }
    if ($loadText -like 'WARNUNG*') { Write-Host $loadText }
    foreach ($w in @($rows | Where-Object { $_.Note })) { Write-Host ("[{0}] {1}" -f $w.Shard, $w.Note) }
    foreach ($l in $caughtUp) { Write-Cut $l }
    foreach ($l in ($real | Select-Object -First 80)) { Write-Cut $l }
    if ($real.Count -gt 80) { Write-Host "... und $($real.Count - 80) weitere" }
    if ($flakyKeys.Count) {
        Write-Host $(if ($real.Count) { $flakyHead -replace ' \(Exit 2\)', '' } else { $flakyHead })
        foreach ($k in $flakyKeys) { Write-Cut ("  [{0}] {1} {2}, {3}. Mal: {4}{5}" -f $k.Shard, $k.Kind, $k.Key, $k.Count, $k.Lines[0], $(if ($k.Lines.Count -gt 1) { " (+$($k.Lines.Count - 1))" })) }
    }
    Write-Host ("{0} Zeilen rot, {1} Schluessel wackelig; Details: {2}" -f $real.Count, $flakyKeys.Count, (Join-Path $WorkDir 'summary.txt'))
}
if ($DryRun) { exit $exitCode }
[IO.File]::WriteAllLines((Join-Path $WorkDir 'summary.txt'), $report)

# Measured step times (balance of the next run): <WorkDir>\tour_times.json, with -SaveTimes also tools\test_times.json.
if ($measured.Count -gt 0) {
    foreach ($k in $measured.Keys) { $times.tour[$k] = [Math]::Round($measured[$k], 1) }
    $obj = [ordered]@{ _note = $TimesNote
        tour = [ordered]@{ }; mp = [ordered]@{ }; mpDefault = $times.mpDefault; tourDefault = $times.tourDefault }
    foreach ($k in (@('intro', 'outro') + $tourKeys)) { if ($times.tour.ContainsKey($k)) { $obj.tour[$k] = $times.tour[$k] } }
    foreach ($k in ($times.mp.Keys | Sort-Object)) { $obj.mp[$k] = $times.mp[$k] }
    $json = ($obj | ConvertTo-Json -Depth 4) -replace "`r`n", "`n"
    [IO.File]::WriteAllText((Join-Path $WorkDir 'tour_times.json'), $json + "`n")
    if ($SaveTimes) { [IO.File]::WriteAllText($timesFile, $json + "`n"); Write-Info "step times saved to $timesFile" }
}
exit $exitCode

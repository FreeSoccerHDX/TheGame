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
     cavalry+siege+raids) stay together. Each shard gets its own run folder and its own port range (-PortBase, 20 ports
     per shard, port 8765 is never used).
  4. All shards run at once; at the end one summary: per shard checks/failures/minutes, every ok=False / FAIL line,
     exception lines of the tour, total time. Exit code 0 only when every shard passed.

  Focused (small changes): -Only <tour keys> and/or -MpOnly <mp keys>. Only those run (tour keys get "workers,village"
  in front when they come after the village step), still split over up to -TourShards / -MpShards processes.

.PARAMETER Project     Project folder to test (default: the folder this script belongs to).
.PARAMETER Tag         Run tag (default: date_time); work folder <WorkDir> = <WorkRoot>\<Tag>.
.PARAMETER WorkRoot    Where the worker copies go (default %TEMP%\gw_ptest). Must lie outside the project: dotnet build
                       compiles every .cs file below the project folder.
.PARAMETER TourShards  Tour processes (default 5; 0 = no tour).
.PARAMETER MpShards    mp_test.ps1 processes (default 5; 0 = no multiplayer test). Each starts 3-5 Godot processes.
.PARAMETER Only        Focused tour: comma-separated TourSteps keys (also "intro").
.PARAMETER MpOnly      Focused multiplayer test: comma-separated mp_test.ps1 -Only keys.
.PARAMETER SkipBuild   Reuse the worker copies of an earlier run with the same -Tag (no build, import or copy).
.PARAMETER SaveTimes   Write the measured tour step times into <Project>\tools\test_times.json.
.PARAMETER PortBase    First UDP port of the multiplayer shards (default 47200; shard i uses PortBase + 20*i ...).
.PARAMETER NetTimeoutMs  ENet timeout of the multiplayer games (default 60000 instead of the game's 12 s): under the load of
                       ~25 games a client can stall longer than 12 s while it loads the world and was dropped.
.PARAMETER TimeoutMinutes  A shard still running after this is stopped and counted as failed (default 45).
.PARAMETER CpuShare    Share of the logical CPU cores the run may use (default 0.75). The script pins itself to that many
                       cores and runs at BelowNormal priority; every Godot, dotnet and mp_test process it starts inherits
                       both, so the PC stays usable (about 70-80 % load). 1 = all cores.
.PARAMETER DryRun      Only print the shards.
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
    [int]$TourShards = 5,
    [int]$MpShards = 5,
    [string]$Only = '',
    [string]$MpOnly = '',
    [switch]$SkipBuild,
    [switch]$SaveTimes,
    [int]$PortBase = 47200,
    [int]$TimeoutMinutes = 45,
    [int]$NetTimeoutMs = 60000,
    [double]$CpuShare = 0.75,
    [switch]$DryRun,
    [switch]$SkipCore,
    [switch]$ShowAll,
    [string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
)

$ErrorActionPreference = 'Stop'
function Write-Info([string]$text) { if ($ShowAll -or $DryRun) { Write-Host $text } }
# 0.43: limit the run to a share of the cores (children inherit affinity and priority)
if ($CpuShare -gt 0 -and $CpuShare -lt 1 -and -not $DryRun) {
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
New-Item -ItemType Directory -Force $WorkRoot | Out-Null
$WorkRoot = (Resolve-Path $WorkRoot).Path
# Not inside the project: dotnet build compiles every .cs file below the project folder, the copies' too.
if (($WorkRoot.TrimEnd([char]92) + [char]92).StartsWith($Project.TrimEnd([char]92) + [char]92, [StringComparison]::OrdinalIgnoreCase)) { throw "-WorkRoot $WorkRoot lies inside the project $Project (dotnet build would compile the copies): choose a folder outside" }
New-Item -ItemType File -Force (Join-Path $WorkRoot '.gdignore') | Out-Null
$WorkDir = Join-Path $WorkRoot $Tag
$LogDir = Join-Path $WorkDir 'logs'
$Inv = [Globalization.CultureInfo]::InvariantCulture

# ---------------------------------------------------------------- step lists and times

# Extra prerequisites: a step that needs another step from farther back in the tour (key -> keys to run before it).
# Steps are written to run with "workers,village" in front (docs/TESTING.md); add an entry here if one does not.
$TourNeeds = @{ }
$TourLoadSec = 45    # menu, new world, settle (every tour shard)
$MpBaseSec = 240     # connection checks, Anna's minimum 150 s, host + Dora (every multiplayer shard)

$mainCs = Get-Content (Join-Path $Project 'src\Main\Main.cs') -Raw -Encoding UTF8
$i0 = $mainCs.IndexOf('TourSteps() => new()')
if ($i0 -lt 0) { throw 'TourSteps() not found in src/Main/Main.cs' }
$body = $mainCs.Substring($i0, $mainCs.IndexOf('};', $i0) - $i0)
$tourKeys = @([regex]::Matches($body, '\("([a-z0-9]+)",\s*Tour') | ForEach-Object { $_.Groups[1].Value })
$tourIndex = @{ }; for ($q = 0; $q -lt $tourKeys.Count; $q++) { $tourIndex[$tourKeys[$q]] = $q }
$iWorkers = [array]::IndexOf($tourKeys, 'workers'); $iVillage = [array]::IndexOf($tourKeys, 'village')
if ($iWorkers -lt 0 -or $iVillage -lt 0) { throw 'tour keys workers/village not found' }

$mpText = Get-Content (Join-Path $Project 'tools\mp_test.ps1') -Raw -Encoding UTF8
$gk = [regex]::Match($mpText, '\$script:GroupKeys = @\{(.*?)\}\r?\n', 'Singleline').Groups[1].Value
$mpGroups = @([regex]::Matches($gk, "=\s*@\(([^)]*)\)") | ForEach-Object { , @([regex]::Matches($_.Groups[1].Value, "'([a-z0-9_]+)'") | ForEach-Object { $_.Groups[1].Value }) })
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
        $tourShardList += [pscustomobject]@{ Name = "T$n"; Kind = 'tour'; Keys = ($keys -join ','); Est = (TourCost $keys) }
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
    $bins = @(1..([Math]::Min($MpShards, $atoms.Count)) | ForEach-Object { [pscustomobject]@{ Keys = @(); Sec = [double]$MpBaseSec } })
    foreach ($a in ($atoms | Sort-Object { - (($_ | ForEach-Object { MpSec $_ }) | Measure-Object -Sum).Sum })) {
        $bin = $bins | Sort-Object Sec | Select-Object -First 1
        $bin.Keys += $a
        foreach ($x in $a) { $bin.Sec += (MpSec $x) }
    }
    $n = 0
    foreach ($b in $bins) {
        $n++
        $keys = @($mpKeys | Where-Object { $b.Keys -contains $_ })
        $mpShardList += [pscustomobject]@{ Name = "M$n"; Kind = 'mp'; Keys = ($keys -join ','); Est = $b.Sec }
    }
}

$shards = @($tourShardList) + @($mpShardList)
if ($shards.Count -eq 0) { throw 'nothing to run' }
Write-Info ("project {0}`nwork    {1}" -f $Project, $WorkDir)
foreach ($s in $shards) { Write-Info ("  {0,-3} ~{1,4:0} s  {2}" -f $s.Name, $s.Est, $s.Keys) }
if ($DryRun) { return }

# ---------------------------------------------------------------- build once, copy per shard

$t0 = Get-Date
New-Item -ItemType Directory -Force $LogDir | Out-Null
$copies = @{ }
$i = 0
foreach ($s in $shards) { $i++; $copies[$s.Name] = Join-Path $WorkDir ('w{0:00}' -f $i) }
if (-not $SkipBuild) {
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

# ---------------------------------------------------------------- run all shards at once

function Q([string]$a) { if ($a -match '\s') { return '"' + $a + '"' } return $a }
$running = New-Object System.Collections.Generic.List[object]
$mpIndex = 0
foreach ($s in $shards) {
    $copy = $copies[$s.Name]
    $out = Join-Path $LogDir "$($s.Name).log"
    $err = Join-Path $LogDir "$($s.Name).err.log"
    if ($s.Kind -eq 'tour') {
        $r = Join-Path $copy 'run_tour'
        if (Test-Path $r) { Remove-Item $r -Recurse -Force }
        New-Item -ItemType Directory -Force (Join-Path $r 'shots'), (Join-Path $r 'saves') | Out-Null
        Set-Content (Join-Path $r 'settings.json') '{}'
        New-Item -ItemType File -Force (Join-Path $r '.gdignore') | Out-Null
        $a = @('--path', (Q $copy), '--', (Q "--shots=$r\shots"), (Q "--saves=$r\saves"), (Q "--settings=$r\settings.json"), "--tour-only=$($s.Keys)")
        $p = Start-Process -FilePath $Godot -ArgumentList ($a -join ' ') -RedirectStandardOutput $out -RedirectStandardError $err -PassThru -NoNewWindow
    } else {
        $r = Join-Path $copy 'mprun'
        if (Test-Path $r) { Remove-Item $r -Recurse -Force }
        $mpIndex++
        $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Q (Join-Path $copy 'tools\mp_test.ps1')), '-RunDir', (Q $r), '-Strict',
            '-Only', $s.Keys, '-PortBase', ($PortBase + 20 * $mpIndex), '-NetTimeoutMs', $NetTimeoutMs, '-Godot', (Q $Godot))
        $p = Start-Process -FilePath 'powershell' -ArgumentList ($a -join ' ') -RedirectStandardOutput $out -RedirectStandardError $err -PassThru -NoNewWindow
    }
    $null = $p.Handle
    $running.Add([pscustomobject]@{ Shard = $s; Proc = $p; Out = $out; Started = Get-Date; Minutes = 0.0; TimedOut = $false })
}
Write-Info ("{0:mm\:ss} started {1} shards, logs {2}" -f ((Get-Date) - $t0), $shards.Count, $LogDir)

# The core tests run beside the shards.
$core = $null
if (-not $SkipCore) {
    $coreOut = Join-Path $LogDir 'core.log'
    $env:GW_CORETESTS_LOG = Join-Path $LogDir 'core_full.log'
    $core = Start-Process -FilePath 'dotnet' -ArgumentList ('run --project ' + (Q (Join-Path $Project 'tools\CoreTests'))) -RedirectStandardOutput $coreOut -RedirectStandardError (Join-Path $LogDir 'core.err.log') -PassThru -NoNewWindow
    $null = $core.Handle
}

$pending = New-Object System.Collections.Generic.List[object]; foreach ($r in $running.ToArray()) { $pending.Add($r) }
while ($pending.Count -gt 0) {
    Start-Sleep -Seconds 5
    foreach ($r in $pending.ToArray()) {
        $age = ((Get-Date) - $r.Started).TotalMinutes
        if (-not $r.Proc.HasExited -and $age -gt $TimeoutMinutes) {
            Write-Info ("{0:mm\:ss} {1} still running after {2} min: stopped" -f ((Get-Date) - $t0), $r.Shard.Name, $TimeoutMinutes)
            & taskkill /T /F /PID $r.Proc.Id 2>&1 | Out-Null
            $r.TimedOut = $true
        }
        if ($r.Proc.HasExited -or $r.TimedOut) {
            $r.Minutes = [Math]::Round($age, 1)
            $pending.Remove($r) | Out-Null
            Write-Info ("{0:mm\:ss} {1} finished after {2} min" -f ((Get-Date) - $t0), $r.Shard.Name, $r.Minutes)
        }
    }
}

# ---------------------------------------------------------------- summary

function Read-Text([string]$path) { if (Test-Path $path) { return @(Get-Content $path -Encoding UTF8) } return @() }
$failLines = New-Object System.Collections.Generic.List[string]
$measured = @{ }
$allOk = $true
$coreText = 'nicht gelaufen'
if ($core) {
    if (-not $core.WaitForExit($TimeoutMinutes * 60000)) { & taskkill /T /F /PID $core.Id 2>&1 | Out-Null }
    $coreLines = @(Read-Text $coreOut | Where-Object { $_.Trim() })
    $coreText = "$($coreLines | Select-Object -Last 1)"
    if ($core.ExitCode -ne 0) {
        $allOk = $false
        $cf = @($coreLines | Where-Object { $_ -match '^FAIL ' })
        foreach ($l in $cf) { $failLines.Add("[core] $l") }
        if (-not $cf.Count) { $failLines.Add("[core] $($coreLines | Select-Object -Last 3)") }
    }
}
$rows = foreach ($r in $running) {
    $s = $r.Shard
    $text = Read-Text $r.Out
    if ($s.Kind -eq 'tour') {
        $health = $text | Where-Object { $_ -match '^\[auto\] tour health: (\d+) steps, (\d+) checks, (\d+) failed' } | Select-Object -First 1
        if ($health) { $null = $health -match '(\d+) checks, (\d+) failed'; $checks = [int]$Matches[1]; $failed = [int]$Matches[2] }
        else { $checks = @($text | Where-Object { $_ -match '^\[auto\].*ok=(True|False)' }).Count; $failed = @($text | Where-Object { $_ -match '^\[auto\].*ok=False' }).Count }
        $done = [bool]($text | Where-Object { $_ -match '^\[auto\] done' })
        $exc = @($text + (Read-Text ($r.Out -replace '\.log$', '.err.log')) | Where-Object { $_ -match 'Unhandled exception|^\s*System\.[A-Za-z.]*Exception|\[auto\] failed' })
        $fl = @($text | Where-Object { $_ -match '^\[auto\] tour health: failed in ' } | ForEach-Object { $_ -replace '^\[auto\] tour health: failed in ', '' })
        if (-not $health) { $fl = @($text | Where-Object { $_ -match '^\[auto\].*ok=False' }) }
        foreach ($l in $fl) { $failLines.Add("[$($s.Name)] $l") }
        foreach ($l in ($exc | Select-Object -First 5)) { $failLines.Add("[$($s.Name)] exception: $l") }
        $tt = $text | Where-Object { $_ -match '^\[auto\] tour time: ' } | Select-Object -Last 1
        if ($tt) { foreach ($m in [regex]::Matches($tt, '([a-z0-9]+)=([0-9.]+)')) { $measured[$m.Groups[1].Value] = [double]::Parse($m.Groups[2].Value, $Inv) } }
        $pass = $done -and $failed -eq 0 -and $exc.Count -eq 0 -and -not $r.TimedOut
        $note = @(); if (-not $done) { $note += 'no [auto] done' }; if ($exc.Count) { $note += "$($exc.Count) exception lines" }; if ($r.TimedOut) { $note += 'timed out' }
    } else {
        $sum = $text | Where-Object { $_ -match '(\d+) checks, (\d+) failed; needs-rules checks failed: (\d+)' } | Select-Object -Last 1
        if ($sum) { $null = $sum -match '(\d+) checks, (\d+) failed'; $checks = [int]$Matches[1]; $failed = [int]$Matches[2] } else { $checks = 0; $failed = 0 }
        foreach ($l in @($text | Where-Object { $_ -match '^FAIL ' })) { $failLines.Add("[$($s.Name)] $l") }
        $pass = [bool]$sum -and $failed -eq 0 -and -not $r.TimedOut -and $r.Proc.ExitCode -eq 0
        $note = @(); if (-not $sum) { $note += 'no summary line' }; if ($r.TimedOut) { $note += 'timed out' }
        if (-not $sum) { foreach ($l in @(Read-Text ($r.Out -replace '\.log$', '.err.log') | Where-Object { $_.Trim() } | Select-Object -First 4)) { $failLines.Add("[$($s.Name)] mp_test.ps1 stopped: $l") } }
    }
    if (-not $pass) { $allOk = $false }
    [pscustomobject]@{ Shard = $s.Name; Result = $(if ($pass) { 'PASS' } else { 'FAIL' }); Checks = $checks; Failed = $failed; Min = $r.Minutes; Note = ($note -join ', '); Keys = $s.Keys }
}

$report = New-Object System.Collections.Generic.List[string]
$report.Add(($rows | Format-Table Shard, Result, Checks, Failed, Min, Note -AutoSize | Out-String -Width 200).TrimEnd())
$tr = @($rows | Where-Object { $_.Shard -like 'T*' }); $mr = @($rows | Where-Object { $_.Shard -like 'M*' })
if ($tr.Count) { $report.Add(("tour: {0} checks, {1} failed in {2} shards" -f ($tr | Measure-Object Checks -Sum).Sum, ($tr | Measure-Object Failed -Sum).Sum, $tr.Count)) }
if ($mr.Count) { $report.Add(("mp:   {0} checks, {1} failed in {2} shards (connection/sync checks repeat per shard)" -f ($mr | Measure-Object Checks -Sum).Sum, ($mr | Measure-Object Failed -Sum).Sum, $mr.Count)) }
if ($failLines.Count) {
    $report.Add('failed lines:')
    # Whole lines, wrapped at 150 characters (continuation lines indented), so nothing is cut off.
    foreach ($l in $failLines) {
        $rest = $l; $first = $true
        while ($rest.Length -gt 0) {
            $n = [Math]::Min(150, $rest.Length)
            if ($n -lt $rest.Length) { $sp = $rest.LastIndexOf(' ', $n - 1, $n); if ($sp -gt 60) { $n = $sp + 1 } }
            $report.Add($(if ($first) { '  ' } else { '      ' }) + $rest.Substring(0, $n).TrimEnd())
            $rest = $rest.Substring($n); $first = $false
        }
    }
}
$report.Add(("total {0:0.0} min (wall), {1}; shards: {2}; logs {3}" -f ((Get-Date) - $t0).TotalMinutes, $(if ($allOk) { 'ALL PASSED' } else { 'FAILURES' }), (($rows | ForEach-Object { "$($_.Shard)=$($_.Keys)" }) -join ' | '), $LogDir))
if ($ShowAll) { $report | ForEach-Object { Write-Host $_ } }
elseif ($allOk) { Write-Host ("ALLES OK ({0} Pruefungen, {1}, {2:0} min)" -f ($rows | Measure-Object Checks -Sum).Sum, $coreText, ((Get-Date) - $t0).TotalMinutes) }
else {
    # Only what failed, one line each, cut at 300 characters (whole lines: summary.txt).
    foreach ($w in @($rows | Where-Object { $_.Note })) { Write-Host ("[{0}] {1}" -f $w.Shard, $w.Note) }
    foreach ($l in ($failLines | Select-Object -First 80)) { Write-Host $(if ($l.Length -gt 300) { $l.Substring(0, 300) + ' ...' } else { $l }) }
    if ($failLines.Count -gt 80) { Write-Host "... und $($failLines.Count - 80) weitere" }
    Write-Host ("{0} gescheitert; Details: {1}" -f $failLines.Count, (Join-Path $WorkDir 'summary.txt'))
}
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
if (-not $allOk) { exit 1 }
exit 0

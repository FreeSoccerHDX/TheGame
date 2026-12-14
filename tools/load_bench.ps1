<#
.SYNOPSIS
  0.19 load test (docs/PERFORMANCE.md "0.19"): runs the headless authority bench (--bench-load) for
  one or more presets several times and prints the median of each run's numbers.

.DESCRIPTION
  Each run writes <RunDir>\<preset>_<n>.json (machine-readable, LoadBenchResult) and .csv (one row per
  profiler section). At the end the script writes <RunDir>\summary.csv (one row per run) and prints per
  preset the median over the runs: tick median/p95/p99, the three most expensive systems, memory,
  save/load time and size, snapshot size. The machine is usually busy (other tests), so several short
  runs and their median are more reliable than one long run.

.PARAMETER Presets  Comma-separated: small (1 000 workers), large (10 000), huge (30 000 on a 100 000² world).
.PARAMETER Runs     Runs per preset (default 3).
.PARAMETER Seconds  Measured seconds of simulated play per run (default: the preset's 20).
.PARAMETER Extra    More arguments for the game (e.g. "--no-events --bench-workers=5000").

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File tools\load_bench.ps1 -Presets small,large,huge -Runs 3
#>
param(
    [string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe",
    [string]$RunDir = "",
    [string]$Presets = "small,large,huge",
    [int]$Runs = 3,
    [double]$Seconds = 0,
    [string]$Extra = ""
)

$ErrorActionPreference = 'Stop'
$Project = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path $Godot)) { throw "Godot not found: $Godot" }
if (-not $RunDir) { $RunDir = Join-Path ([IO.Path]::GetTempPath()) ('gw_loadbench_' + (Get-Date -Format 'yyyyMMdd_HHmmss')) }
New-Item -ItemType Directory -Force $RunDir | Out-Null
$RunDir = (Resolve-Path $RunDir).Path
Write-Host "run folder: $RunDir"
$Inv = [Globalization.CultureInfo]::InvariantCulture
[Console]::OutputEncoding = [Text.Encoding]::UTF8

function Median([double[]]$v) {
    if ($v.Count -eq 0) { return 0 }
    $s = $v | Sort-Object
    $n = $s.Count
    if ($n % 2 -eq 1) { return [double]$s[[int](($n - 1) / 2)] }
    return ([double]$s[$n / 2 - 1] + [double]$s[$n / 2]) / 2
}

$rows = New-Object System.Collections.Generic.List[object]
$failed = 0
foreach ($preset in ($Presets -split ',' | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
    $results = @()
    for ($i = 1; $i -le $Runs; $i++) {
        $json = Join-Path $RunDir "$($preset)_$i.json"
        $log = Join-Path $RunDir "$($preset)_$i.log"
        $gargs = @('--headless', '--path', $Project, '--', "--bench-load=$preset", "--bench-out=$json")
        if ($Seconds -gt 0) { $gargs += "--bench-seconds=$($Seconds.ToString($Inv))" }
        if ($Extra) { $gargs += ($Extra -split ' ' | Where-Object { $_ }) }
        $t0 = Get-Date
        $p = Start-Process -FilePath $Godot -ArgumentList $gargs -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru -NoNewWindow -Wait
        $wall = ((Get-Date) - $t0).TotalSeconds
        if (-not (Test-Path $json)) {
            Write-Host ("{0} run {1}: no result (exit {2}), see {3}" -f $preset, $i, $p.ExitCode, $log)
            $failed++
            continue
        }
        $r = Get-Content $json -Raw | ConvertFrom-Json
        $results += $r
        $top = ($r.sections | Where-Object { $_.depth -eq 0 } | Select-Object -First 3 | ForEach-Object { [string]::Format($Inv, '{0} {1:0.000}', $_.name, $_.avgMs) }) -join ', '
        Write-Host ([string]::Format($Inv, "{0} run {1}: tick median {2:0.000} p95 {3:0.000} p99 {4:0.000} ms | {5} | save {6:0} ms {7:0.00} MB (main thread {11:0.0} ms, background {12:0} ms, {13} ticks meanwhile, max {14:0.0} ms), load {8:0} ms ok={9} | {10:0} s",
            $preset, $i, $r.tick.medianMs, $r.tick.p95Ms, $r.tick.p99Ms, $top, $r.saveMs, ($r.saveBytes / 1MB), $r.loadMs, $r.loadVerified, $wall,
            $r.saveCaptureMs, $r.saveWriteMs, $r.saveTicksDuringWrite, $r.saveMaxTickMs))
        if (-not $r.loadVerified) { $failed++ }
        $rows.Add([pscustomobject]@{
            preset = $preset; run = $i; workers = $r.workers; world = $r.worldSize; buildings = $r.buildings; enemies = $r.enemies
            tick_median_ms = $r.tick.medianMs; tick_p95_ms = $r.tick.p95Ms; tick_p99_ms = $r.tick.p99Ms; tick_max_ms = $r.tick.maxMs
            units_avg_ms = (($r.sections | Where-Object { $_.name -eq 'units' }).avgMs)
            managed_mb = $r.managedMb; working_set_mb = $r.workingSetMb; save_ms = $r.saveMs; save_capture_ms = $r.saveCaptureMs; save_write_ms = $r.saveWriteMs; save_bytes = $r.saveBytes
            load_ms = $r.loadMs; load_ok = $r.loadVerified; snapshot_bytes = $r.snapshotBytes; net_bytes_s = $r.netBytesPerSecond; populate_ms = $r.populateMs
        })
    }
    if ($results.Count -gt 0) {
        $m = { param($sel) Median ([double[]]@($results | ForEach-Object $sel)) }
        Write-Host ([string]::Format($Inv, "== {0} (median of {1}): tick median {2:0.000} p95 {3:0.000} p99 {4:0.000} ms, units {5:0.000} ms avg, memory {6:0} MB managed / {7:0} MB, save {8:0} ms {9:0.00} MB (main thread {13:0.0} ms, background {14:0} ms), load {10:0} ms, snapshot {11:0} KB, populate {12:0} ms",
            $preset, $results.Count, (& $m { $_.tick.medianMs }), (& $m { $_.tick.p95Ms }), (& $m { $_.tick.p99Ms }),
            (& $m { ($_.sections | Where-Object { $_.name -eq 'units' }).avgMs }), (& $m { $_.managedMb }), (& $m { $_.workingSetMb }),
            (& $m { $_.saveMs }), ((& $m { $_.saveBytes }) / 1MB), (& $m { $_.loadMs }), ((& $m { $_.snapshotBytes }) / 1KB), (& $m { $_.populateMs }),
            (& $m { $_.saveCaptureMs }), (& $m { $_.saveWriteMs })))
        Write-Host ("   " + $results[-1].summary)
    }
}
$rows | Export-Csv -NoTypeInformation -Encoding UTF8 (Join-Path $RunDir 'summary.csv')
Write-Host "summary -> $(Join-Path $RunDir 'summary.csv')"
if ($failed -gt 0) { Write-Host "$failed run(s) failed"; exit 1 }
exit 0

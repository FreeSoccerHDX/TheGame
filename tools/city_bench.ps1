<#
.SYNOPSIS
  0.51: the town of the benchmark (600 buildings, 1 500 gnomes, --bench-city) against fixed limits. A step before every release
  (docs/TESTING.md).

.DESCRIPTION
  Two kinds of limits:
  - counted (garbage per frame and per tick, draw calls, triangles): the same on a busy computer.
  - times (tick, frames per second): other programs only make them worse, so the best of up to -Runs runs counts, and the script
    stops as soon as every limit was kept once. The limits lie far above a quiet run: they catch a tick that got twice as slow,
    not one of 10 %. For such a comparison run old and new in turn (docs/PERFORMANCE.md).
  Needs a window (graphics card; it opens outside the screens); about one minute a run. Exit 0 = all limits kept, 1 = a limit was broken in every run,
  2 = the benchmark did not finish.

.PARAMETER Runs     At most this many runs (default 3).
.PARAMETER Project  The project folder, already built (default: the one of this script).

.EXAMPLE
  powershell -NoProfile -ExecutionPolicy Bypass -File tools\city_bench.ps1
#>
param(
    [string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe",
    [string]$Project = (Split-Path -Parent $PSScriptRoot),
    [string]$RunDir = "",
    [int]$Runs = 3,
    [int]$Frames = 300
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $Godot)) { throw "Godot not found: $Godot" }
if (-not $RunDir) { $RunDir = Join-Path ([IO.Path]::GetTempPath()) ('gw_citybench_' + (Get-Date -Format 'yyyyMMdd_HHmmss')) }
New-Item -ItemType Directory -Force $RunDir | Out-Null

# Per view: name, limit, 'max' (at most) or 'min' (at least).
$limits = [ordered]@{
    near = @(@('kbPerFrame', 60, 'max'), @('kbPerTick', 25, 'max'), @('draws', 9000, 'max'), @('primsK', 12000, 'max'), @('tickMs', 14, 'max'), @('fps', 10, 'min'))
    far  = @(@('kbPerFrame', 60, 'max'), @('kbPerTick', 25, 'max'), @('draws', 9000, 'max'), @('primsK', 16000, 'max'), @('tickMs', 14, 'max'), @('fps', 10, 'min'))
    top  = @(@('kbPerFrame', 45, 'max'), @('kbPerTick', 25, 'max'), @('draws', 8000, 'max'), @('primsK', 16000, 'max'), @('tickMs', 14, 'max'), @('fps', 10, 'min'))
}
$best = @{}
$finished = 0
function Broken {
    foreach ($view in $limits.Keys) {
        foreach ($l in $limits[$view]) {
            $v = $best["$view.$($l[0])"]
            if ($null -eq $v -or ($l[2] -eq 'max' -and $v -gt $l[1]) -or ($l[2] -eq 'min' -and $v -lt $l[1])) { "$view $($l[0]): $v (limit $($l[2]) $($l[1]))" }
        }
    }
}
for ($i = 1; $i -le $Runs; $i++) {
    $dir = Join-Path $RunDir "run$i"
    New-Item -ItemType Directory -Force $dir | Out-Null
    $log = Join-Path $dir 'log.txt'
    $gargs = @('--path', "`"$Project`"", '--audio-driver', 'Dummy', '--position', '3000,4000', '--resolution', '1600x900', '--', '--bench-city=near,far,top', "--bench-frames=$Frames", "`"--saves=$dir\saves`"", "`"--settings=$dir\settings.json`"")
    $p = Start-Process -FilePath $Godot -ArgumentList $gargs -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru -NoNewWindow
    $null = $p.Handle
    if (-not $p.WaitForExit(600000)) { Stop-Process -Id $p.Id -Force; Write-Host "run ${i}: stopped after 10 minutes, see $log"; continue }
    $results = @(Select-String -LiteralPath $log -Pattern '^\[city47\] result (\{.*\})' | ForEach-Object { $_.Matches[0].Groups[1].Value | ConvertFrom-Json })
    if ($results.Count -lt $limits.Count) { Write-Host "run ${i}: only $($results.Count) views (exit $($p.ExitCode)), see $log"; continue }
    $finished++
    foreach ($r in $results) {
        Write-Host ("run {0} {1,-4}: {2,5} FPS, tick {3} ms (p95 {4}), {5} KB a frame ({6} main thread), {7} KB a tick, {8} draws, {9}k triangles" -f $i, $r.view, $r.fps, $r.tickMs, $r.tickP95Ms, $r.kbPerFrame, $r.mainKbPerFrame, $r.kbPerTick, $r.draws, $r.primsK)
        foreach ($l in $limits[$r.view]) {
            $key = "$($r.view).$($l[0])"; $v = [double]$r.($l[0])
            if (-not $best.ContainsKey($key) -or ($l[2] -eq 'max' -and $v -lt $best[$key]) -or ($l[2] -eq 'min' -and $v -gt $best[$key])) { $best[$key] = $v }
        }
    }
    if (@(Broken).Count -eq 0) { break }
}
if ($finished -eq 0) { Write-Host "NO RESULT, logs in $RunDir"; exit 2 }
$broken = @(Broken)
if ($broken.Count -eq 0) { Write-Host "OK: all limits kept ($finished run(s))"; exit 0 }
Write-Host "TOO SLOW in $finished run(s):"
$broken | ForEach-Object { Write-Host "  $_" }
exit 1

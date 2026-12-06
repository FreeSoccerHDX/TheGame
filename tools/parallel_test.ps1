<#
.SYNOPSIS
Runs the full single-player tour and the full multiplayer test split into parts, several at the same time.

.DESCRIPTION
The project is built and imported once, then copied into one folder per slot (<WorkDir>\slot<N>), so parallel
Godot runs never share an import cache. Jobs (tour parts with --tour-only, mp_test parts with -Only) are taken from a
queue, longest first; at most -Slots run at once. At the end every part is listed with its result and every failed
line is printed. Exit code 0 only when every part passed.

A multiplayer part starts 4-6 Godot processes, a tour part one: on a 12-core PC 4-6 slots is a good value. Under
heavy load timing-sensitive checks can fail: rerun a failed part on its own before changing code (-Parts).

.EXAMPLE
powershell -File tools\parallel_test.ps1 -WorkDir C:\Temp\ptest
powershell -File tools\parallel_test.ps1 -WorkDir C:\Temp\ptest -SkipCopy -Parts mp-combat,tour-combat
#>
param(
    [string]$WorkDir = (Join-Path ([IO.Path]::GetTempPath()) 'ms_ptest'),
    [int]$Slots = 5,
    [string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe",
    [switch]$SkipCopy,
    [string[]]$Parts = @()
)

$ErrorActionPreference = 'Stop'
$Project = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path $Godot)) { throw "Godot not found: $Godot" }
New-Item -ItemType Directory -Force $WorkDir | Out-Null
$WorkDir = (Resolve-Path $WorkDir).Path
$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$LogDir = Join-Path $WorkDir "logs_$stamp"
New-Item -ItemType Directory -Force $LogDir | Out-Null

# Tour parts: steps that need the village get "workers,village" in front (the focused tour runs them in TourSteps order).
$village = 'workers,village'
$tourParts = [ordered]@{
    'tour-basics'    = 'crafting,vitals,building,stations,mods,daynight'
    'tour-world'     = 'levels,machines,power,foundation,jump,uiscale,path'
    'tour-economy'   = "$village,ux,tech,jobs,food,techtree,foodstock"
    'tour-forest'    = "$village,forestry,fieldcare,manygnomes,map"
    'tour-buildflow' = "$village,construction,tools,mine,towncentre,toolmaking,upgrades"
    'tour-ui'        = "$village,cursor,orders,terrain,buildhint,menus,controls,buildingui,profiler"
    'tour-animals'   = "$village,animals,ramp"
    'tour-combat'    = "$village,combat,defense"
    'tour-joblogic'  = "$village,jobs,joblogic"
    'tour-hero'      = "$village,combat,runes,heroskills,caves"
    'tour-industry'  = "power,$village,upgrades,buildingui,industry"
    'tour-living'    = "$village,factions,events,grounding,heroskills,intelligence"
    'tour-modding'   = "crafting,vitals,building,stations,mods,menus,$village,modmanager,assetpacks,scripts"
    'tour-server'    = "$village,jobs,manygnomes,joblogic,scaling,backups,menus"
    'tour-seasons'   = "daynight,$village,jobs,food,fieldcare,events,seasons,diplomacy,audio"
    'tour-army'      = "$village,tech,techtree,military,workerlevels,intelligence,diplomacy,clan,machines,power,farsim"
}
# Multiplayer parts: groups of tools/mp_test.ps1 ($script:GroupKeys); every part also runs the connection checks.
$mpParts = [ordered]@{
    'mp-basics'    = 'crafting,vitals,building,stations,levels,machines,power,jump,mods'
    'mp-economy'   = 'workers,village,research,jobs,food,foodstock,joblogic'
    'mp-buildflow' = 'construction,tools,mine,towncentre,toolmaking,upgrades'
    'mp-forest'    = 'forestry,fieldcare,orders,controls,buildingui'
    'mp-animals'   = 'animals,ramp'
    'mp-combat'    = 'combat,defense'
    'mp-hero'      = 'runes,heroskills,caves'
    'mp-industry'  = 'power,upgrades,industry'
    'mp-living'    = 'factions,events,heroskills,intelligence'
    'mp-modding'   = 'mods,assets,scripts'
    'mp-server'    = 'admin,diplomacy,seasons,interest,clan'
    'mp-army'      = 'military,workerlevels,intelligence,farsim,industry'
}

$jobs = New-Object System.Collections.Generic.List[object]
foreach ($k in $mpParts.Keys) { $jobs.Add([pscustomobject]@{ Name = $k; Kind = 'mp'; Keys = $mpParts[$k] }) }
foreach ($k in $tourParts.Keys) { $jobs.Add([pscustomobject]@{ Name = $k; Kind = 'tour'; Keys = $tourParts[$k] }) }
if ($Parts.Count -gt 0) {
    $want = @($Parts | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })
    $unknown = @($want | Where-Object { $n = $_; -not ($jobs | Where-Object { $_.Name -eq $n }) })
    if ($unknown.Count -gt 0) { throw "unknown part(s): $($unknown -join ', '). Known: $(($jobs | ForEach-Object Name) -join ', ')" }
    $jobs = [System.Collections.Generic.List[object]]@($jobs | Where-Object { $want -contains $_.Name })
}
$Slots = [Math]::Max(1, [Math]::Min($Slots, $jobs.Count))

# ---------------------------------------------------------------- prepare the slot copies
$slotDirs = @(1..$Slots | ForEach-Object { Join-Path $WorkDir "slot$_" })
if (-not $SkipCopy) {
    Write-Host "build + import $Project"
    Push-Location $Project
    try {
        $build = & dotnet build 2>&1
        if ($LASTEXITCODE -ne 0) { $build | Select-Object -Last 20 | Write-Host; throw 'dotnet build failed' }
    } finally { Pop-Location }
    & $Godot --path $Project --import --headless *> (Join-Path $LogDir 'import.log')
    foreach ($d in $slotDirs) {
        Write-Host "copy -> $d"
        robocopy $Project $d /MIR /XD .git run mprun __pycache__ /XF *.tmp mp.log /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { throw "robocopy to $d failed ($LASTEXITCODE)" }
        # Leftover test folders of earlier runs in the copy (run*, mprun*) are not part of the project.
        Get-ChildItem $d -Directory | Where-Object { $_.Name -match '^(run|mprun)' } | Remove-Item -Recurse -Force
    }
} else {
    foreach ($d in $slotDirs) { if (-not (Test-Path (Join-Path $d 'project.godot'))) { throw "no slot copy in $d (run without -SkipCopy first)" } }
}

# ---------------------------------------------------------------- run the queue
function Quote([string]$s) { return '"' + $s + '"' }

function Start-Part($job, [string]$slot) {
    $out = Join-Path $LogDir "$($job.Name).log"
    $err = Join-Path $LogDir "$($job.Name).err.log"
    if ($job.Kind -eq 'tour') {
        $r = Join-Path $slot "run_$($job.Name)"
        if (Test-Path $r) { Remove-Item $r -Recurse -Force }
        New-Item -ItemType Directory -Force (Join-Path $r 'shots'), (Join-Path $r 'saves') | Out-Null
        Set-Content (Join-Path $r 'settings.json') '{}'
        New-Item (Join-Path $r '.gdignore') -ItemType File -Force | Out-Null
        $a = @('--path', (Quote $slot), '--', "--shots=$(Quote (Join-Path $r 'shots'))", "--saves=$(Quote (Join-Path $r 'saves'))",
            "--settings=$(Quote (Join-Path $r 'settings.json'))", "--tour-only=$($job.Keys)")
        $p = Start-Process -FilePath $Godot -ArgumentList $a -RedirectStandardOutput $out -RedirectStandardError $err -WindowStyle Minimized -PassThru
    } else {
        $r = Join-Path $WorkDir "mprun_$($job.Name)_$stamp"
        $a = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Quote (Join-Path $slot 'tools\mp_test.ps1')), '-RunDir', (Quote $r),
            '-Strict', '-Only', $job.Keys, '-Godot', (Quote $Godot))
        $p = Start-Process -FilePath 'powershell' -ArgumentList $a -RedirectStandardOutput $out -RedirectStandardError $err -WindowStyle Minimized -PassThru
    }
    return [pscustomobject]@{ Job = $job; Slot = $slot; Proc = $p; Out = $out; Started = Get-Date }
}

$t0 = Get-Date
$queue = New-Object System.Collections.Generic.Queue[object]
foreach ($j in $jobs) { $queue.Enqueue($j) }
$free = New-Object System.Collections.Generic.Queue[string]
foreach ($d in $slotDirs) { $free.Enqueue($d) }
$running = New-Object System.Collections.Generic.List[object]
$done = New-Object System.Collections.Generic.List[object]
Write-Host ("{0} parts on {1} slots, logs: {2}" -f $jobs.Count, $Slots, $LogDir)

while ($queue.Count -gt 0 -or $running.Count -gt 0) {
    while ($queue.Count -gt 0 -and $free.Count -gt 0) {
        $j = $queue.Dequeue()
        $run = Start-Part $j $free.Dequeue()
        $running.Add($run)
        Write-Host ("{0:mm\:ss} start {1} ({2})" -f ((Get-Date) - $t0), $j.Name, $j.Keys)
    }
    Start-Sleep -Seconds 3
    foreach ($run in @($running)) {
        if (-not $run.Proc.HasExited) { continue }
        $running.Remove($run) | Out-Null
        $free.Enqueue($run.Slot)
        $run | Add-Member -NotePropertyName Minutes -NotePropertyValue ([Math]::Round(((Get-Date) - $run.Started).TotalMinutes, 1))
        $done.Add($run)
        Write-Host ("{0:mm\:ss} done  {1} after {2} min" -f ((Get-Date) - $t0), $run.Job.Name, $run.Minutes)
    }
}

# ---------------------------------------------------------------- results
$allOk = $true
$failLines = New-Object System.Collections.Generic.List[string]
$rows = foreach ($run in $done) {
    $text = if (Test-Path $run.Out) { Get-Content $run.Out -Encoding UTF8 } else { @() }
    if ($run.Job.Kind -eq 'tour') {
        $ok = @($text | Where-Object { $_ -match '^\[auto\].*ok=True' }).Count
        $bad = @($text | Where-Object { $_ -match '^\[auto\].*ok=False' })
        $finished = [bool]($text | Where-Object { $_ -match '^\[auto\] done' })
        $exc = @($text | Where-Object { $_ -match 'Unhandled exception|System\.\w+Exception' })
        $pass = $bad.Count -eq 0 -and $finished -and $exc.Count -eq 0
        $summary = "$ok ok, $($bad.Count) failed" + $(if (-not $finished) { ', no [auto] done' } else { '' }) + $(if ($exc.Count) { ", $($exc.Count) exception lines" } else { '' })
        foreach ($l in $bad + $exc) { $failLines.Add("[$($run.Job.Name)] $l") }
    } else {
        $sum = $text | Where-Object { $_ -match '\d+ checks, \d+ failed' } | Select-Object -Last 1
        $pass = [bool]("$sum" -match '\d+ checks, 0 failed; needs-rules checks failed: 0')
        $summary = if ($sum) { ("$sum" -replace '\. Logs:.*$', '') } else { 'no summary line (crashed?)' }
        foreach ($l in @($text | Where-Object { $_ -match '^FAIL ' })) { $failLines.Add("[$($run.Job.Name)] $l") }
    }
    if (-not $pass) { $allOk = $false }
    [pscustomobject]@{ Part = $run.Job.Name; Result = $(if ($pass) { 'PASS' } else { 'FAIL' }); Minutes = $run.Minutes; Summary = $summary }
}
$rows | Sort-Object Part | Format-Table -AutoSize | Out-String -Width 220 | Write-Host
if ($failLines.Count -gt 0) {
    Write-Host 'Failed lines:'
    foreach ($l in $failLines) { Write-Host ("  " + $l.Substring(0, [Math]::Min(400, $l.Length))) }
}
Write-Host ("total {0:0.0} min, {1} parts, {2}; logs: {3}" -f ((Get-Date) - $t0).TotalMinutes, $done.Count, $(if ($allOk) { 'ALL PASSED' } else { 'FAILURES' }), $LogDir)
if (-not $allOk) { exit 1 }

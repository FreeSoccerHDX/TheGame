<#
.SYNOPSIS
    0.49: takes the pictures of the loading screen (assets/ui/loading) from the game itself.

.DESCRIPTION
    Builds the game, runs the tour step "start49" with --loading-pictures (villages of src/World/MenuVillage49.cs without UI,
    1920x1080) and copies the pictures. Run it after changing building models or the village. About two minutes.

.EXAMPLE
    tools\build_loading.ps1
#>
param([string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe")

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$target = Join-Path $project 'assets\ui\loading'
$run = Join-Path ([System.IO.Path]::GetTempPath()) ('gw_loading_' + $PID)
New-Item -ItemType Directory -Force "$run\shots", $target | Out-Null

dotnet build (Join-Path $project 'Gnomeworks.csproj') -v q -nologo
if ($LASTEXITCODE -ne 0) { throw 'the build failed' }
$ErrorActionPreference = 'Continue' # Godot's warnings on stderr are no failure
& $Godot --audio-driver Dummy --position 3000,4000 --path $project -- "--shots=$run\shots" "--saves=$run\saves" "--settings=$run\settings.json" --tour-only=start49 --loading-pictures *> "$run\log.txt"
$ErrorActionPreference = 'Stop'
foreach ($name in 'village', 'town', 'coast') {
    $file = "$run\shots\$name.jpg"
    if (-not (Test-Path $file)) { throw "no picture $name (log: $run\log.txt)" }
    Copy-Item $file $target -Force
}
& $Godot --headless --path $project --import | Out-Null
Remove-Item $run -Recurse -Force

<#
.SYNOPSIS
    0.48: draws the icons of all buildings (0.52: also bow, crossbow and arrows) from their 3D models (src/Tour/IconSheet.cs) into assets/icons.

.DESCRIPTION
    Builds the game, renders the models in a small Godot window off the screen and lets Godot import new pictures.
    Run it after changing a model of a building or of these weapons. About one minute for all.

.EXAMPLE
    tools\build_icons.ps1
    tools\build_icons.ps1 -Only house,mill
    tools\build_icons.ps1 -Only bow,crossbow,arrows
    tools\build_icons.ps1 -OutDir C:\Temp\icons
#>
param(
    [string[]]$Only = @(),
    [string]$OutDir = '',
    [string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$target = if ($OutDir) { [System.IO.Path]::GetFullPath($OutDir) } else { Join-Path $project 'assets\icons' }

function Invoke-Godot([string[]]$Arguments, [string]$What) {
    # Arguments with spaces (project folder) must be quoted for Start-Process.
    $quoted = $Arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
    $p = Start-Process -FilePath $Godot -ArgumentList $quoted -NoNewWindow -PassThru
    $null = $p.Handle
    if (-not $p.WaitForExit(180000)) { $p.Kill(); throw "$What took longer than 3 minutes" }
    if ($p.ExitCode -ne 0) { throw "$What failed (exit code $($p.ExitCode))" }
}

dotnet build (Join-Path $project 'Gnomeworks.csproj') -v q -nologo
if ($LASTEXITCODE -ne 0) { throw 'the build failed' }

$arguments = @('--audio-driver', 'Dummy', '--path', $project, '--disable-vsync', '--position', '3000,2000', 'res://src/Tour/IconSheet.tscn', '--', "--icons-out=$target")
if ($Only.Count -gt 0) { $arguments += '--icons-only=' + ($Only -join ',') }
Invoke-Godot $arguments 'drawing the icons'
if (-not $OutDir) { Invoke-Godot @('--headless', '--path', $project, '--import') 'the import' }

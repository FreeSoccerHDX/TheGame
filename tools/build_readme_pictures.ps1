<#
.SYNOPSIS
    0.49: takes the pictures of README.md (docs/bilder) from the game itself.

.DESCRIPTION
    Builds the game and runs the tour step "delivery49" with --readme-pictures (src/Tour/ReadmePictures49.cs): fight, winter,
    ship and cave without UI. Village and town are the pictures of the loading screen (tools/build_loading.ps1). The step takes
    several pictures of the fight (kampf1..4) and the cave (hoehle1..6): -Fight and -Cave choose one. About four minutes.

.EXAMPLE
    tools\build_readme_pictures.ps1 -Fight 1 -Cave 5
#>
param(
    [int]$Fight = 1,
    [int]$Cave = 5,
    [string]$RunDir = '',
    [string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$project = Split-Path -Parent $PSScriptRoot
$target = Join-Path $project 'docs\bilder'
$run = if ($RunDir) { $RunDir } else { Join-Path ([System.IO.Path]::GetTempPath()) ('gw_readme_' + $PID) }
if (-not $RunDir) {
    dotnet build (Join-Path $project 'Gnomeworks.csproj') -v q -nologo
    if ($LASTEXITCODE -ne 0) { throw 'the build failed' }
    New-Item -ItemType Directory -Force "$run\shots" | Out-Null
    $ErrorActionPreference = 'Continue' # Godot's warnings on stderr are no failure
    & $Godot --audio-driver Dummy --position 3000,4000 --path $project -- "--shots=$run\shots" "--saves=$run\saves" "--settings=$run\settings.json" --tour-only=workers,village,delivery49 --readme-pictures *> "$run\log.txt"
    $ErrorActionPreference = 'Stop'
}
New-Item -ItemType Directory -Force $target | Out-Null
$jpeg = [System.Drawing.Imaging.ImageCodecInfo]::GetImageEncoders() | Where-Object { $_.MimeType -eq 'image/jpeg' }
$options = New-Object System.Drawing.Imaging.EncoderParameters 1
$options.Param[0] = New-Object System.Drawing.Imaging.EncoderParameter ([System.Drawing.Imaging.Encoder]::Quality), ([long]82)
$loading = Join-Path $project 'assets\ui\loading'
$sources = [ordered]@{ dorf = "$loading\village.jpg"; stadt = "$loading\town.jpg"; kampf = "$run\shots\kampf$Fight.jpg"; winter = "$run\shots\winter.jpg"; schiff = "$run\shots\schiff.jpg"; hoehle = "$run\shots\hoehle$Cave.jpg" }
foreach ($name in $sources.Keys) {
    if (-not (Test-Path -LiteralPath $sources[$name])) { throw "no picture $($sources[$name])" }
    $in = [System.Drawing.Image]::FromFile($sources[$name])
    $out = New-Object System.Drawing.Bitmap 960, 540
    $g = [System.Drawing.Graphics]::FromImage($out)
    $g.InterpolationMode = 'HighQualityBicubic'
    $g.DrawImage($in, 0, 0, 960, 540)
    $out.Save((Join-Path $target "$name.jpg"), $jpeg, $options)
    $g.Dispose(); $out.Dispose(); $in.Dispose()
}
if (-not $RunDir) { Remove-Item $run -Recurse -Force }
Write-Host "Pictures in $target"

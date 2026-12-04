<#
.SYNOPSIS
    Packs the Modulare Sandbox project folder into ModularSandbox-<version>.zip for a GitHub release.

.DESCRIPTION
    - The version is read from project.godot (application/config/version); the release tag must be v<version>.
    - Every file is stored below the top-level folder "ModularSandbox/" inside the zip.
    - Not packed: .git (anywhere), .godot, bin, obj, .vs and screenshots at the top level, tools/*/bin, tools/*/obj,
      __pycache__ anywhere, *.tmp, *.user, *.pyc and earlier release zips.
    - ModularSandbox/release_manifest.txt lists every packed file. The in-game updater compares the
      manifests of the installed and the new version and removes source files (src/ only) that the
      new version no longer ships, so stale C# files cannot break the build.
    - Nothing is uploaded. Upload example (by hand):
        gh release create v<version> "<zip>" --repo FreeSoccerHDX/TheGame --title "Modulare Sandbox <version>" --notes-file notes.md

.PARAMETER ProjectDir
    Project folder (contains project.godot). Default: the parent folder of this script's folder.

.PARAMETER OutDir
    Folder for the zip. Default: %TEMP%\ModularSandbox-release.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\make_release.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\make_release.ps1 -ProjectDir D:\ModularSandbox -OutDir D:\out
#>
param(
    [string]$ProjectDir = (Split-Path -Parent $PSScriptRoot),
    [string]$OutDir = (Join-Path ([System.IO.Path]::GetTempPath()) 'ModularSandbox-release')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$ProjectDir = (Resolve-Path -LiteralPath $ProjectDir).ProviderPath.TrimEnd('\')
$projectFile = Join-Path $ProjectDir 'project.godot'
if (-not (Test-Path -LiteralPath $projectFile -PathType Leaf)) { throw "No project.godot in $ProjectDir" }
foreach ($required in @('Spiel starten.cmd', 'ModularSandbox.csproj')) {
    if (-not (Test-Path -LiteralPath (Join-Path $ProjectDir $required) -PathType Leaf)) { throw "Missing $required in $ProjectDir" }
}

# Version from the [application] section of project.godot.
$version = $null
$section = ''
foreach ($line in [System.IO.File]::ReadAllLines($projectFile, [System.Text.Encoding]::UTF8)) {
    $t = $line.Trim()
    if ($t -match '^\[(.+)\]$') { $section = $Matches[1]; continue }
    if ($section -eq 'application' -and $t -match '^config/version\s*=\s*"([^"]*)"') { $version = $Matches[1].Trim() }
}
if (-not $version) { throw 'application/config/version not found in project.godot' }
if ($version -notmatch '^\d+(\.\d+)*([-+][0-9A-Za-z.-]+)?$') { throw "Unexpected version '$version' in project.godot" }

New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDir = (Resolve-Path -LiteralPath $OutDir).ProviderPath.TrimEnd('\')
$zipPath = Join-Path $OutDir "ModularSandbox-$version.zip"

$excludeTopDirs = @('.godot', 'bin', 'obj', '.vs', 'screenshots')
$excludeAnyDirs = @('__pycache__', '.vs', '.git')
$excludeFiles = @('*.tmp', '*.user', '*.pyc')

function Get-PackFiles([string]$Dir, [string]$Rel) {
    foreach ($item in (Get-ChildItem -LiteralPath $Dir -Force | Sort-Object Name)) {
        $r = if ($Rel) { "$Rel/$($item.Name)" } else { $item.Name }
        if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) { continue }
        if ($item.PSIsContainer) {
            if (-not $Rel -and $excludeTopDirs -contains $item.Name) { continue }
            if ($excludeAnyDirs -contains $item.Name) { continue }
            if ($r -match '^tools/[^/]+/(bin|obj)$') { continue }
            if ($item.FullName.TrimEnd('\') -eq $OutDir) { continue }
            Get-PackFiles $item.FullName $r
            continue
        }
        $skip = $false
        foreach ($pattern in $excludeFiles) { if ($item.Name -like $pattern) { $skip = $true } }
        if (-not $Rel -and ($item.Name -eq 'release_manifest.txt' -or $item.Name -like 'ModularSandbox-*.zip')) { $skip = $true }
        if ($item.FullName -eq $zipPath) { $skip = $true }
        if (-not $skip) { [pscustomobject]@{ Full = $item.FullName; Rel = $r } }
    }
}

$files = @(Get-PackFiles $ProjectDir '')
if ($files.Count -eq 0) { throw "Nothing to pack in $ProjectDir" }

if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
$stream = [System.IO.File]::Open($zipPath, [System.IO.FileMode]::CreateNew)
$zip = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in $files) {
        [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.Full, 'ModularSandbox/' + $f.Rel, [System.IO.Compression.CompressionLevel]::Optimal)
    }
    $manifest = New-Object System.Text.StringBuilder
    [void]$manifest.Append("# ModularSandbox $version - files of this release package (used by the in-game updater to remove stale source files)`n")
    foreach ($f in $files) { [void]$manifest.Append($f.Rel + "`n") }
    $entry = $zip.CreateEntry('ModularSandbox/release_manifest.txt', [System.IO.Compression.CompressionLevel]::Optimal)
    $writer = New-Object System.IO.StreamWriter($entry.Open(), (New-Object System.Text.UTF8Encoding($false)))
    try { $writer.Write($manifest.ToString()) } finally { $writer.Dispose() }
} finally {
    $zip.Dispose()
    $stream.Dispose()
}

# Quick self-check of the result.
$check = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
try {
    $names = @($check.Entries | ForEach-Object { $_.FullName })
    foreach ($needed in @('ModularSandbox/project.godot', 'ModularSandbox/Spiel starten.cmd', 'ModularSandbox/release_manifest.txt')) {
        if ($names -notcontains $needed) { throw "Self-check failed: $needed missing in $zipPath" }
    }
    $bad = @($names | Where-Object { $_ -match '(^|/)(\.godot|obj|bin)/' -and $_ -notmatch '^ModularSandbox/(assets|data|docs|scenes|shaders|src)/' })
    if ($bad.Count -gt 0) { throw "Self-check failed: build output packed: $($bad[0])" }
} finally {
    $check.Dispose()
}

$size = (Get-Item -LiteralPath $zipPath).Length / 1MB
Write-Host ("Packed {0} files of {1} (version {2}), {3:N1} MB" -f $files.Count, $ProjectDir, $version, $size)
Write-Host ("Release tag must be v{0}; asset name ModularSandbox-{0}.zip" -f $version)
Write-Output $zipPath

<#
.SYNOPSIS
    0.35: builds the player releases of Gnomeworks (Godot .NET export) and the source zip.

.DESCRIPTION
    Output (OutDir), <version> from project.godot:
      Gnomeworks-<version>-windows.zip   Gnomeworks.exe (+ .console.exe for the server script), Gnomeworks.pck,
                                             data_Gnomeworks_windows_x86_64\ (.NET runtime + game code),
                                             "Server starten.cmd", LICENSE.txt, THIRD_PARTY.txt, licenses\,
                                             build_info.txt (version, world format), release_manifest.txt
      Gnomeworks-<version>-linux.zip     Gnomeworks.x86_64, Gnomeworks.pck, data_Gnomeworks_linuxbsd_x86_64/,
                                             start.sh, start-server.sh, gnomeworks.service, build_info.txt,
                                             share/ (0.42: menu entry, icons 16..512 px, AppStream metainfo; the
                                             installer puts them in place), ... (Unix permissions: binaries and scripts 0755)
      Gnomeworks-<version>.zip           source package for modders (tools\make_release.ps1, unchanged)
      start-server.sh                        the Linux server script as a separate asset (wget it onto a bare server)
      Server-starten.cmd                     0.42: the Windows server script as a separate asset (downloads the game next to it)
      SHA256SUMS                             0.42: "<sha256>  <asset>" of every asset above (sha256sum -c), unsigned
      release_notes.md                       0.49: text of the GitHub release: the fixed head tools\dist\release_notes.md
                                             (what to download, SmartScreen, language, "Weltformat: <n>") and the section
                                             "## <version>" of docs\CHANGELOG.md. The in-game updater reads the world format
                                             from it to warn before the download: always publish with this file
    0.49: player builds are compiled with GW_PLAYER (environment GW_PLAYER_BUILD=1 for Gnomeworks.csproj): no guided tour, no
    test switches, no example mods. -TestBuild keeps them (to run the tour in an exported build); never upload such a build.
    Afterwards check the result: tools\check_release.ps1 -OutDir <OutDir>.
    0.42: the .NET runtime of both builds leaves out what a player never needs (debugger and dump support, the
    standalone garbage collectors, LTTng tracing, Visual Basic): $TrimmedRuntimeFiles; their deps.json entries go too.
    Every zip has one top-level folder "Gnomeworks/". Nothing is uploaded. Upload (by the lead):
      gh release create v<version> <OutDir>\Gnomeworks-<version>-windows.zip <OutDir>\Gnomeworks-<version>-linux.zip
         <OutDir>\Gnomeworks-<version>.zip <OutDir>\start-server.sh ... --repo FreeSoccerHDX/TheGame --title "Gnomeworks <version>" --notes-file <OutDir>\release_notes.md
      (the script prints the whole command)

    Export: Godot (console exe) --headless --export-release "<preset>" (export_presets.cfg: "Windows Desktop", "Linux").
    The .NET part is published self-contained, so it needs the runtime pack Microsoft.NETCore.App.Runtime.<rid>
    (win-x64, linux-x64). nuget.config builds offline: the pack must be in the NuGet cache (~\.nuget\packages). The
    script pins the export to the newest cached runtime version (environment GW_EXPORT_RUNTIME_VERSION, read by
    Gnomeworks.csproj) and stops with a clear message if a pack is missing. -AllowNuGetDownload lets the export
    fetch missing packs from nuget.org (about 35 MB per platform, once).
    0.51: the game code is compiled ahead (PublishReadyToRun). That needs the pack Microsoft.NETCore.App.Crossgen2.win-x64
    in the version of the runtime, for both platforms (also fetched by -AllowNuGetDownload, once).

.PARAMETER Platforms   windows, linux or both (default both).
.PARAMETER OutDir      Default: %TEMP%\Gnomeworks-release.
.PARAMETER Godot       Godot 4.7.2 .NET console executable (export templates 4.7.2.stable.mono installed).
.PARAMETER AllowNuGetDownload  Allow the export to download missing .NET runtime packs from nuget.org.
.PARAMETER NoReadyToRun  Leave the code to the compiler at run time (smaller, but the first use of everything stutters; for comparisons).
.PARAMETER SkipSource  Do not build the source zip.
.PARAMETER TestBuild   With the guided tour, the test switches and the example mods; no release notes, not for upload.

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\build_release.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\build_release.ps1 -Platforms windows -OutDir D:\out
#>
param(
    [string]$ProjectDir = (Split-Path -Parent $PSScriptRoot),
    [string]$OutDir = (Join-Path ([System.IO.Path]::GetTempPath()) 'Gnomeworks-release'),
    [string[]]$Platforms = @('windows', 'linux'),
    [string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe",
    [switch]$AllowNuGetDownload,
    [switch]$NoReadyToRun,
    [switch]$SkipSource,
    [switch]$TestBuild
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Platforms = @($Platforms | ForEach-Object { "$_".Split(',') } | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ })
foreach ($p in $Platforms) { if ($p -notin @('windows', 'linux')) { throw "Unknown platform '$p' (windows, linux)" } }
if (-not (Test-Path -LiteralPath $Godot -PathType Leaf)) { throw "Godot not found: $Godot" }
$ProjectDir = (Resolve-Path -LiteralPath $ProjectDir).ProviderPath.TrimEnd('\')
if (-not (Test-Path -LiteralPath (Join-Path $ProjectDir 'export_presets.cfg'))) { throw "No export_presets.cfg in $ProjectDir" }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null
$OutDir = (Resolve-Path -LiteralPath $OutDir).ProviderPath.TrimEnd('\')
if ($OutDir.StartsWith($ProjectDir + '\', [StringComparison]::OrdinalIgnoreCase)) { throw "OutDir must be outside the project folder (Godot would import the build)." }

# ---------------------------------------------------------------- version
$version = $null
$section = ''
foreach ($line in [System.IO.File]::ReadAllLines((Join-Path $ProjectDir 'project.godot'), [System.Text.Encoding]::UTF8)) {
    $t = $line.Trim()
    if ($t -match '^\[(.+)\]$') { $section = $Matches[1]; continue }
    if ($section -eq 'application' -and $t -match '^config/version\s*=\s*"([^"]*)"') { $version = $Matches[1].Trim() }
}
if (-not $version -or $version -notmatch '^\d+(\.\d+)*([-+][0-9A-Za-z.-]+)?$') { throw "No valid application/config/version in project.godot" }
Write-Host "Gnomeworks $version -> $OutDir"
$formatLine = Select-String -LiteralPath (Join-Path $ProjectDir 'src\Game\WorldFormat45.cs') -Pattern 'const int Current = (\d+);' | Select-Object -First 1
if (-not $formatLine) { throw 'WorldFormat.Current not found in src\Game\WorldFormat45.cs' }
$worldFormat = $formatLine.Matches[0].Groups[1].Value

# ---------------------------------------------------------------- .NET runtime packs (offline export)
$rids = @{ windows = 'win-x64'; linux = 'linux-x64' }
$nugetRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE '.nuget\packages' }
$installed = @(& dotnet --list-runtimes | Where-Object { $_ -match '^Microsoft\.NETCore\.App (10\.\d+\.\d+) ' } | ForEach-Object { [version]($_ -replace '^Microsoft\.NETCore\.App (\S+) .*$', '$1') } | Sort-Object -Descending)
$wanted = if ($installed.Count -gt 0) { $installed[0] } else { $null }
$common = $null
foreach ($p in $Platforms) {
    $dir = Join-Path $nugetRoot ("microsoft.netcore.app.runtime." + $rids[$p])
    $have = @(if (Test-Path -LiteralPath $dir) { Get-ChildItem -LiteralPath $dir -Directory | Where-Object { $_.Name -match '^10\.\d+\.\d+$' } | ForEach-Object { [version]$_.Name } })
    if ($have.Count -eq 0) {
        if (-not $AllowNuGetDownload) {
            throw ("The .NET runtime pack Microsoft.NETCore.App.Runtime.$($rids[$p]) is not in the NuGet cache ($nugetRoot). " +
                   "The export of '$p' needs it once: run again with -AllowNuGetDownload (downloads it from nuget.org, about 35 MB), " +
                   "or leave the platform out (-Platforms windows).")
        }
        $common = @()
        continue
    }
    if ($null -eq $common) { $common = $have } elseif ($common.Count -gt 0) { $common = @($common | Where-Object { $have -contains $_ }) }
}
$pin = $null
if ($common -and $common.Count -gt 0) {
    $best = ($common | Sort-Object -Descending)[0]
    if (-not $wanted -or $best -ne $wanted) { $pin = $best.ToString() }
}
if ($pin) { $env:GW_EXPORT_RUNTIME_VERSION = $pin; Write-Host ".NET runtime of the builds: $pin (newest in the NuGet cache; installed: $wanted)" }
else { Remove-Item Env:GW_EXPORT_RUNTIME_VERSION -ErrorAction SilentlyContinue; Write-Host ".NET runtime of the builds: $wanted" }
# 0.51: compiled ahead (Gnomeworks.csproj). The compiler has the version of the runtime.
if ($NoReadyToRun) { Remove-Item Env:GW_READY_TO_RUN -ErrorAction SilentlyContinue }
else {
    $crossgen = Join-Path $nugetRoot ('microsoft.netcore.app.crossgen2.win-x64\' + $(if ($pin) { $pin } else { "$wanted" }))
    if (-not (Test-Path -LiteralPath $crossgen) -and -not $AllowNuGetDownload) {
        throw "The pack $crossgen is missing. Run again with -AllowNuGetDownload (downloads it from nuget.org once), or with -NoReadyToRun."
    }
    $env:GW_READY_TO_RUN = '1'
}
# No lingering MSBuild nodes or compiler servers (they would inherit and hold Godot's output pipes).
$env:MSBUILDDISABLENODEREUSE = '1'
$env:DOTNET_CLI_USE_MSBUILD_SERVER = '0'
$env:UseSharedCompilation = 'false'
if ($TestBuild) { Remove-Item Env:GW_PLAYER_BUILD -ErrorAction SilentlyContinue } else { $env:GW_PLAYER_BUILD = '1' } # Gnomeworks.csproj
if ($AllowNuGetDownload) { $env:RestoreAdditionalProjectSources = 'https://api.nuget.org/v3/index.json' }

# ---------------------------------------------------------------- import once
if (-not (Test-Path -LiteralPath (Join-Path $ProjectDir '.godot\imported'))) {
    Write-Host 'Importing assets (first run) ...'
    & $Godot --headless --path $ProjectDir --import *> (Join-Path $OutDir 'import.log')
}

# ---------------------------------------------------------------- helpers
$utf8 = New-Object System.Text.UTF8Encoding($false)

function Get-RelFiles([string]$Root) {
    Get-ChildItem -LiteralPath $Root -Recurse -File -Force | Sort-Object FullName | ForEach-Object {
        [pscustomobject]@{ Full = $_.FullName; Rel = $_.FullName.Substring($Root.Length + 1).Replace('\', '/') }
    }
}

# Writes a zip with the top folder "Gnomeworks/". $ExecNames: relative paths that get Unix mode 0755 (others 0644);
# with -Unix the central directory says "made by Unix", so unzip/bsdtar/python apply the modes.
function New-ReleaseZip([string]$StageRoot, [string]$ZipPath, [string[]]$ExecNames, [switch]$Unix) {
    if (Test-Path -LiteralPath $ZipPath) { Remove-Item -LiteralPath $ZipPath -Force }
    $files = @(Get-RelFiles $StageRoot)
    $stream = [System.IO.File]::Open($ZipPath, [System.IO.FileMode]::CreateNew)
    $zip = New-Object System.IO.Compression.ZipArchive($stream, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($f in $files) {
            $entry = [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.Full, 'Gnomeworks/' + $f.Rel, [System.IO.Compression.CompressionLevel]::Optimal)
            if ($Unix) {
                $mode = if ($ExecNames -contains $f.Rel) { 0x81ED } else { 0x81A4 } # regular file 0755 / 0644
                $entry.ExternalAttributes = [int]($mode -shl 16)
            }
        }
    } finally {
        $zip.Dispose()
        $stream.Dispose()
    }
    if ($Unix) { Set-ZipMadeByUnix $ZipPath }
    return $files.Count
}

# Sets the host byte of "version made by" in every central directory record to 3 (Unix).
function Set-ZipMadeByUnix([string]$ZipPath) {
    $bytes = [System.IO.File]::ReadAllBytes($ZipPath)
    $eocd = -1
    for ($i = $bytes.Length - 22; $i -ge [Math]::Max(0, $bytes.Length - 65557); $i--) {
        if ($bytes[$i] -eq 0x50 -and $bytes[$i + 1] -eq 0x4B -and $bytes[$i + 2] -eq 0x05 -and $bytes[$i + 3] -eq 0x06) { $eocd = $i; break }
    }
    if ($eocd -lt 0) { throw "No end of central directory in $ZipPath" }
    $count = [BitConverter]::ToUInt16($bytes, $eocd + 10)
    $offset = [BitConverter]::ToUInt32($bytes, $eocd + 16)
    if ($count -eq 0xFFFF -or $offset -eq 0xFFFFFFFF) { throw "Zip64 archive not supported: $ZipPath" }
    $pos = [int]$offset
    for ($n = 0; $n -lt $count; $n++) {
        if ([BitConverter]::ToUInt32($bytes, $pos) -ne 0x02014B50) { throw "Broken central directory in $ZipPath at $pos" }
        $bytes[$pos + 5] = 3
        $nameLen = [BitConverter]::ToUInt16($bytes, $pos + 28)
        $extraLen = [BitConverter]::ToUInt16($bytes, $pos + 30)
        $commentLen = [BitConverter]::ToUInt16($bytes, $pos + 32)
        $pos += 46 + $nameLen + $extraLen + $commentLen
    }
    [System.IO.File]::WriteAllBytes($ZipPath, $bytes)
}

function Copy-Text([string]$Source, [string]$Dest, [switch]$Crlf) {
    $text = [System.IO.File]::ReadAllText($Source, $utf8).Replace("`r`n", "`n")
    if ($Crlf) { $text = $text.Replace("`n", "`r`n") }
    [System.IO.File]::WriteAllText($Dest, $text, $utf8)
}

# ---------------------------------------------------------------- export per platform
$presets = @{ windows = 'Windows Desktop'; linux = 'Linux' }
$binaries = @{ windows = @('Gnomeworks.exe', 'Gnomeworks.console.exe'); linux = @('Gnomeworks.x86_64') }
$dist = Join-Path $ProjectDir 'tools\dist'
$AppId = 'io.github.FreeSoccerHDX.Gnomeworks' # 0.42: menu entry, icons, metainfo (tools\dist\linux, installer)
# 0.42: runtime files a player never needs (patterns, both platforms). Tested by starting the trimmed Windows build.
$TrimmedRuntimeFiles = @('createdump', 'createdump.exe', 'libmscordbi.so', 'mscordbi.dll', 'libmscordaccore.so', 'mscordaccore.dll',
    'mscordaccore_*.dll', 'libclrgc*.so', 'clrgc*.dll', 'libcoreclrtraceptprovider.so', 'Microsoft.VisualBasic*.dll')

# Deletes the trimmed runtime files below $DataDir and their entries in every *.deps.json there; returns the count.
function Remove-RuntimeExtras([string]$DataDir) {
    $gone = @(Get-ChildItem -LiteralPath $DataDir -Recurse -File | Where-Object { $n = $_.Name; @($TrimmedRuntimeFiles | Where-Object { $n -like $_ }).Count -gt 0 })
    if ($gone.Count -eq 0) { return 0 }
    $names = @($gone | ForEach-Object { $_.Name })
    $gone | Remove-Item -Force
    foreach ($deps in @(Get-ChildItem -LiteralPath $DataDir -Recurse -File -Filter '*.deps.json')) {
        $json = [System.IO.File]::ReadAllText($deps.FullName) | ConvertFrom-Json
        $changed = $false
        foreach ($target in @($json.targets.PSObject.Properties)) {
            foreach ($lib in @($target.Value.PSObject.Properties)) {
                foreach ($kind in @('runtime', 'native')) {
                    $group = $lib.Value.$kind
                    if ($null -eq $group) { continue }
                    foreach ($asset in @($group.PSObject.Properties)) {
                        if ($names -contains (Split-Path -Leaf $asset.Name)) { $group.PSObject.Properties.Remove($asset.Name); $changed = $true }
                    }
                }
            }
        }
        if ($changed) { [System.IO.File]::WriteAllText($deps.FullName, ($json | ConvertTo-Json -Depth 32), $utf8) }
    }
    return $gone.Count
}

# The Linux desktop files under share/ (freedesktop layout): menu entry, hicolor icons, AppStream metainfo.
function Add-LinuxShare([string]$Root) {
    $src = Join-Path $dist 'linux'
    $apps = Join-Path $Root 'share\applications'
    $meta = Join-Path $Root 'share\metainfo'
    New-Item -ItemType Directory -Force -Path $apps, $meta | Out-Null
    Copy-Text (Join-Path $src "$AppId.desktop") (Join-Path $apps "$AppId.desktop")
    $xml = [System.IO.File]::ReadAllText((Join-Path $src "$AppId.metainfo.xml"), $utf8).Replace("`r`n", "`n").Replace('@VERSION@', $version).Replace('@DATE@', (Get-Date -Format 'yyyy-MM-dd'))
    [System.IO.File]::WriteAllText((Join-Path $meta "$AppId.metainfo.xml"), $xml, $utf8)
    foreach ($png in Get-ChildItem -LiteralPath (Join-Path $src 'icons') -Filter '*.png') {
        $n = [IO.Path]::GetFileNameWithoutExtension($png.Name)
        $dir = Join-Path $Root "share\icons\hicolor\${n}x${n}\apps"
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        Copy-Item -LiteralPath $png.FullName -Destination (Join-Path $dir "$AppId.png")
    }
}
# 0.49: terms and notices next to the program: LICENSE.txt, THIRD_PARTY.txt and those of the shipped .NET runtime.
function Add-Licenses([string]$Root, [string]$Platform) {
    foreach ($n in @('LICENSE.txt', 'THIRD_PARTY.txt')) { Copy-Text (Join-Path $ProjectDir $n) (Join-Path $Root $n) -Crlf:($Platform -eq 'windows') }
    $packs = Join-Path $nugetRoot ('microsoft.netcore.app.runtime.' + $rids[$Platform])
    $runtime = if ($pin) { $pin } elseif ($wanted) { $wanted.ToString() } else { '' }
    $pack = Join-Path $packs $runtime
    if (-not $runtime -or -not (Test-Path -LiteralPath $pack)) { $pack = (Get-ChildItem -LiteralPath $packs -Directory | Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1).FullName }
    $dir = Join-Path $Root 'licenses\dotnet'
    New-Item -ItemType Directory -Force -Path $dir | Out-Null
    foreach ($n in @('LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT')) { Copy-Item -LiteralPath (Join-Path $pack $n) -Destination (Join-Path $dir $n) }
}

$results = @()
foreach ($p in $Platforms) {
    $stage = Join-Path $OutDir "stage_$p"
    if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
    $root = Join-Path $stage 'Gnomeworks'
    New-Item -ItemType Directory -Force -Path $root | Out-Null
    $log = Join-Path $OutDir "export_$p.log"
    $target = Join-Path $root $binaries[$p][0]
    Write-Host "Exporting $p ($($presets[$p])) ..."
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $proc = Start-Process -FilePath $Godot -ArgumentList @('--headless', '--path', "`"$ProjectDir`"", '--export-release', "`"$($presets[$p])`"", "`"$target`"") `
        -RedirectStandardOutput $log -RedirectStandardError "$log.err" -PassThru -NoNewWindow
    $null = $proc.Handle
    # The console wrapper can outlive the export while a .NET build server still holds its output pipe: once the pck
    # is written ("savepack" done) give it 60 s, then end it (also a hard limit of 20 min).
    $doneAt = $null
    while (-not $proc.HasExited) {
        Start-Sleep -Seconds 2
        if (-not $doneAt -and (Select-String -LiteralPath $log -Pattern 'DONE.*savepack' -Quiet -ErrorAction SilentlyContinue)) { $doneAt = Get-Date }
        if (($doneAt -and ((Get-Date) - $doneAt).TotalSeconds -gt 60) -or $sw.Elapsed.TotalMinutes -gt 20) {
            Write-Host '  Godot did not exit after the export: ending it'
            Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
            break
        }
    }
    $text = (Get-Content -LiteralPath $log -Raw -ErrorAction SilentlyContinue) + (Get-Content -LiteralPath "$log.err" -Raw -ErrorAction SilentlyContinue)
    # Godot ends with exit code 0 even when the .NET part failed: check the log and the files.
    $failed = $text -match 'Export \.NET Project: Failed|Project export for preset .* failed|Cannot export project'
    $dotnetDir = if ($p -eq 'linux') { 'data_Gnomeworks_linuxbsd_x86_64' } else { "data_Gnomeworks_${p}_x86_64" } # Godot's platform name
    $missing = @($binaries[$p] + @('Gnomeworks.pck', $dotnetDir) | Where-Object { -not (Test-Path -LiteralPath (Join-Path $root $_)) })
    if ($failed -or $missing.Count -gt 0) {
        $buildLog = Get-ChildItem (Join-Path (Split-Path -Parent $Godot) 'editor_data\mono\build_logs') -Recurse -Filter msbuild_log.txt -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
        $hint = if ($buildLog) { (Select-String -LiteralPath $buildLog.FullName -Pattern 'error' | Select-Object -First 3 | ForEach-Object { $_.Line.Trim() }) -join "`n" } else { '' }
        throw "Export of $p failed (exit $($proc.ExitCode), missing: $($missing -join ', ')). Log: $log`n$hint"
    }
    Write-Host ("  exported in {0:N0} s" -f $sw.Elapsed.TotalSeconds)
    $trimmed = Remove-RuntimeExtras (Join-Path $root $dotnetDir)
    Write-Host "  left out $trimmed runtime files (debugger, dumps, extra GCs, tracing, Visual Basic)"

    # The example mods belong to the source package; a test build reads them from the folder next to the binary.
    if ($TestBuild) { Copy-Item -LiteralPath (Join-Path $ProjectDir 'mods') -Destination (Join-Path $root 'mods') -Recurse }
    Add-Licenses $root $p
    $exec = @($binaries[$p])
    if ($p -eq 'windows') {
        Copy-Text (Join-Path $dist 'Server starten.cmd') (Join-Path $root 'Server starten.cmd') -Crlf
    } else {
        foreach ($s in @('start.sh', 'start-server.sh')) { Copy-Text (Join-Path $dist $s) (Join-Path $root $s); $exec += $s }
        Copy-Text (Join-Path $dist 'gnomeworks.service') (Join-Path $root 'gnomeworks.service')
        Add-LinuxShare $root
    }
    [System.IO.File]::WriteAllText((Join-Path $root 'build_info.txt'), "# Gnomeworks player build (read by the in-game updater)`nname=Gnomeworks`nversion=$version`nplatform=$p`nworldformat=$worldFormat`n", $utf8)
    $manifest = New-Object System.Text.StringBuilder
    [void]$manifest.Append("# Gnomeworks $version ($p) - files of this build`n")
    foreach ($f in (Get-RelFiles $root)) { [void]$manifest.Append($f.Rel + "`n") }
    [void]$manifest.Append("release_manifest.txt`n")
    [System.IO.File]::WriteAllText((Join-Path $root 'release_manifest.txt'), $manifest.ToString(), $utf8)

    $zipPath = Join-Path $OutDir "Gnomeworks-$version-$p.zip"
    $n = New-ReleaseZip $root $zipPath $exec -Unix:($p -eq 'linux')
    $results += [pscustomobject]@{ Asset = Split-Path -Leaf $zipPath; Files = $n; MB = [Math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 1); Path = $zipPath }
}

if ($Platforms -contains 'linux') {
    Copy-Text (Join-Path $dist 'start-server.sh') (Join-Path $OutDir 'start-server.sh')
    $results += [pscustomobject]@{ Asset = 'start-server.sh'; Files = 1; MB = [Math]::Round((Get-Item -LiteralPath (Join-Path $OutDir 'start-server.sh')).Length / 1MB, 3); Path = (Join-Path $OutDir 'start-server.sh') }
}

if ($Platforms -contains 'windows') {
    # 0.42: the Windows server script as a separate asset (GitHub turns spaces in asset names into dots, hence the dash)
    $cmdOut = Join-Path $OutDir 'Server-starten.cmd'
    Copy-Text (Join-Path $dist 'Server starten.cmd') $cmdOut -Crlf
    $results += [pscustomobject]@{ Asset = 'Server-starten.cmd'; Files = 1; MB = [Math]::Round((Get-Item -LiteralPath $cmdOut).Length / 1MB, 3); Path = $cmdOut }
}

if (-not $SkipSource) {
    Write-Host 'Packing the source zip (tools\make_release.ps1) ...'
    $src = & (Join-Path $PSScriptRoot 'make_release.ps1') -ProjectDir $ProjectDir -OutDir $OutDir | Select-Object -Last 1
    $results += [pscustomobject]@{ Asset = Split-Path -Leaf $src; Files = 0; MB = [Math]::Round((Get-Item -LiteralPath $src).Length / 1MB, 1); Path = $src }
}

$iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
$withInstaller = @($Platforms | Where-Object { $_ -ne 'windows' -or (Test-Path -LiteralPath $iscc) })
if ($withInstaller.Count -lt $Platforms.Count) { Write-Host 'No Windows installer: Inno Setup 7 is not installed (https://jrsoftware.org/isdl.php).' }
if ($withInstaller.Count -gt 0) {
    Write-Host 'Building the installers (tools\build_installers.ps1) ...'
    foreach ($f in @(& (Join-Path $PSScriptRoot 'build_installers.ps1') -OutDir $OutDir -Platforms $withInstaller -Iscc $iscc)) {
        $results += [pscustomobject]@{ Asset = Split-Path -Leaf $f; Files = 1; MB = [Math]::Round((Get-Item -LiteralPath $f).Length / 1MB, 1); Path = $f }
    }
}

# 0.42: checksums of all assets (sha256sum format; start-server.sh falls back to it when GitHub gives no digest).
$sums = Join-Path $OutDir 'SHA256SUMS'
$sumText = ($results | ForEach-Object { (Get-FileHash -LiteralPath $_.Path -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $_.Asset } | Sort-Object { $_.Substring(66) }) -join "`n"
[System.IO.File]::WriteAllText($sums, $sumText + "`n", $utf8)
$results += [pscustomobject]@{ Asset = 'SHA256SUMS'; Files = 1; MB = 0; Path = $sums }

Write-Host ''
$results | Format-Table Asset, MB, Files -AutoSize | Out-String | Write-Host
$assets = ($results | ForEach-Object { '"' + $_.Path + '"' }) -join ' '
if ($TestBuild) {
    Write-Host 'TEST BUILD (tour, test switches, example mods): do not upload.'
} else {
    # 0.49: the text of the release: fixed head + section of this version in docs\CHANGELOG.md
    $changes = ''
    $changelog = Join-Path $ProjectDir 'docs\CHANGELOG.md'
    if (Test-Path -LiteralPath $changelog) {
        $all = [System.IO.File]::ReadAllText($changelog, $utf8).Replace("`r`n", "`n")
        $m = [regex]::Match($all, '(?ms)^## ' + [regex]::Escape($version) + '\b[^\n]*\n(.*?)(?=^## |\z)')
        if ($m.Success) { $changes = $m.Groups[1].Value.Trim() }
    }
    if (-not $changes) { Write-Warning "docs\CHANGELOG.md has no section '## $version': add the news to release_notes.md before publishing." }
    $notes = Join-Path $OutDir 'release_notes.md'
    $head = [System.IO.File]::ReadAllText((Join-Path $dist 'release_notes.md'), $utf8).Replace("`r`n", "`n")
    [System.IO.File]::WriteAllText($notes, $head.Replace('@VERSION@', $version).Replace('@FORMAT@', $worldFormat).Replace('@TEXT@', $changes).TrimEnd() + "`n", $utf8)
    Write-Host "Check:  powershell -NoProfile -ExecutionPolicy Bypass -File tools\check_release.ps1 -OutDir `"$OutDir`""
    Write-Host "Upload: gh release create v$version $assets --repo FreeSoccerHDX/TheGame --title `"Gnomeworks $version`" --notes-file `"$notes`""
}
Remove-Item Env:GW_PLAYER_BUILD -ErrorAction SilentlyContinue
$results | ForEach-Object { $_.Path }

<#
.SYNOPSIS
    Platform check (roadmap stage 48): build, headless dedicated server smoke test and path checks with
    spaces and umlauts in every folder the game writes to.

.DESCRIPTION
    Steps (each prints "[check] <name>: ok=True|False ..."; exit code 0 = all passed):
      1. build     dotnet build of ModularSandbox.csproj, 0 warnings and 0 errors.
      2. import    Godot --headless --import once if .godot\imported is missing.
      3. paths     Creates a run folder whose name contains a space and German umlauts and below it the
                   saves, mods, settings and server config folders (each again with space + umlaut).
                   A test mod (tools/testmods/chain_base) is copied into the mods folder.
      4. server    Starts the dedicated server headless with --saves, --mods, --settings, --config and a
                   free UDP port on 127.0.0.1, lets it run --quit-after seconds and checks: save root,
                   settings file, mod folder and mod loaded, server config, world folder with
                   metadata.json, a clean shutdown save and the shutdown backup zip in backups\.
      5. restore   Damages world_config.json of that world and starts the server again: it must restore
                   the newest backup by itself ("restoreCorrupt") and run normally.
      6. release   Only with -Release: packs the project with tools\make_release.ps1, unpacks the zip into
                   a folder with space + umlaut, imports, builds and runs step 4 from there.
    Also prints the user folders the OS reports (user profile, AppData, Documents incl. OneDrive
    redirection) and whether they contain non-ASCII characters, for bug reports.

    Linux (not automated here, same checks by hand):
      * Godot 4.7.2 .NET for Linux (x86_64) and the .NET 8 SDK; `dotnet build ModularSandbox.csproj`.
      * `godot --headless --path . --import` once, then
        `godot --headless --path . -- --server --world=Test --port=7777 --quit-after=30`.
      * user:// is ~/.local/share/ModularSandbox (custom user dir; or $XDG_DATA_HOME/ModularSandbox); saves,
        mods, settings.json and server.json live there. Paths are case-sensitive: mod ids and data file
        names must match exactly. Run as a service: see docs/SERVER.md (systemd unit, stdin console).

.PARAMETER Godot
    Godot 4.7.2 .NET console executable.

.PARAMETER RunDir
    Run folder. Default: %TEMP%\ms_platform_<time> Pruef Ordner, with u-umlaut (space + umlauts).

.PARAMETER Seconds
    How long each server run lasts (--quit-after). Default 25.

.PARAMETER SkipBuild
    Do not run dotnet build (already built).

.PARAMETER Release
    Also test the release zip unpacked into a folder with space + umlaut (slow: import + build).

.EXAMPLE
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\platform_check.ps1
    powershell -NoProfile -ExecutionPolicy Bypass -File tools\platform_check.ps1 -SkipBuild -Release
#>
param(
    [string]$Godot = "$env:LOCALAPPDATA\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe",
    [string]$RunDir = '',
    [int]$Seconds = 25,
    [switch]$SkipBuild,
    [switch]$Release
)

$ErrorActionPreference = 'Stop'
$Project = Split-Path -Parent $PSScriptRoot
if (-not (Test-Path -LiteralPath $Godot)) { throw "Godot not found: $Godot" }

# Windows PowerShell reads this file as ANSI: build non-ASCII names from char codes.
$ae = [char]0x00E4; $oe = [char]0x00F6; $ue = [char]0x00FC; $ss = [char]0x00DF
$umlaut = "$ae$oe$ue$ss"
if (-not $RunDir) {
    $RunDir = Join-Path ([IO.Path]::GetTempPath()) ('ms_platform_' + (Get-Date -Format 'yyyyMMdd_HHmmss') + " Pr${ue}f Ordner")
}
New-Item -ItemType Directory -Force -Path $RunDir | Out-Null
$RunDir = (Resolve-Path -LiteralPath $RunDir).ProviderPath
Write-Host "run folder: $RunDir"

$script:Results = New-Object System.Collections.Generic.List[object]
function Add-Result([string]$name, [bool]$ok, [string]$detail) {
    $script:Results.Add([pscustomobject]@{ Name = $name; Ok = $ok; Detail = $detail })
    Write-Host ("[check] {0}: ok={1} {2}" -f $name, $ok, $detail)
}

function Get-FreeUdpPort {
    $u = New-Object Net.Sockets.UdpClient (New-Object Net.IPEndPoint ([Net.IPAddress]::Loopback, 0))
    $port = $u.Client.LocalEndPoint.Port
    $u.Close()
    return $port
}

function Quote([string]$a) { if ($a -match '\s') { return '"' + $a + '"' } return $a }

function Read-Utf8([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    $fs = [IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
    try { $text = (New-Object IO.StreamReader($fs, [Text.Encoding]::UTF8)).ReadToEnd() } finally { $fs.Close() }
    return $text -split "`r?`n"
}

function Has-NonAscii([string]$s) { return $s -match '[^\x00-\x7F]' }

# Runs Godot headless with the game arguments, waits for the exit and returns the log lines.
function Invoke-Game([string]$projectDir, [string]$name, [string[]]$gameArgs, [int]$timeout) {
    $all = @('--headless', '--path', $projectDir, '--') + $gameArgs
    $out = Join-Path $RunDir "$name.out"
    $err = Join-Path $RunDir "$name.err"
    $p = Start-Process -FilePath $Godot -ArgumentList (($all | ForEach-Object { Quote $_ }) -join ' ') `
        -RedirectStandardOutput $out -RedirectStandardError $err -PassThru -NoNewWindow
    $null = $p.Handle
    Write-Host ("{0:HH:mm:ss} started {1} (pid {2})" -f (Get-Date), $name, $p.Id)
    if (-not $p.WaitForExit($timeout * 1000)) {
        try { $p.Kill() } catch { }
        Write-Host ("{0:HH:mm:ss} {1} killed after {2} s" -f (Get-Date), $name, $timeout)
        return [pscustomobject]@{ Exit = -1; Lines = (Read-Utf8 $out); Errors = (Read-Utf8 $err) }
    }
    $p.WaitForExit()
    Write-Host ("{0:HH:mm:ss} {1} finished (exit {2})" -f (Get-Date), $name, $p.ExitCode)
    return [pscustomobject]@{ Exit = $p.ExitCode; Lines = (Read-Utf8 $out); Errors = (Read-Utf8 $err) }
}

function First([object[]]$lines, [string]$pattern) { return ($lines | Where-Object { $_ -match $pattern } | Select-Object -First 1) }

# Errors that count as failures (script errors, exceptions); Godot's own shutdown notes do not.
function Get-BadLines($run) {
    return @(($run.Lines + $run.Errors) | Where-Object {
        $_ -match '(ERROR|SCRIPT ERROR|Unhandled exception|Exception:)' -and $_ -notmatch 'leaked at exit|ObjectDB instances'
    })
}

# ---------------------------------------------------------------------------------------------------
# System info (user folders; OneDrive redirects Documents; umlauts in the user name)
$docs = [Environment]::GetFolderPath('MyDocuments')
$appData = [Environment]::GetFolderPath('ApplicationData')
Write-Host ("[info] os {0}; PowerShell {1}; culture {2}" -f [Environment]::OSVersion.VersionString, $PSVersionTable.PSVersion, [Globalization.CultureInfo]::CurrentCulture.Name)
Write-Host ("[info] user profile {0} (non-ASCII {1})" -f $env:USERPROFILE, (Has-NonAscii $env:USERPROFILE))
Write-Host ("[info] AppData {0} (non-ASCII {1})" -f $appData, (Has-NonAscii $appData))
Write-Host ("[info] Documents {0} (OneDrive {1}, non-ASCII {2})" -f $docs, ($docs -match 'OneDrive'), (Has-NonAscii $docs))
Write-Host ("[info] project {0} (non-ASCII {1}, spaces {2})" -f $Project, (Has-NonAscii $Project), ($Project -match ' '))

# ---------------------------------------------------------------------------------------------------
function Test-Build([string]$projectDir, [string]$label) {
    $log = Join-Path $RunDir "build_$label.log"
    Push-Location -LiteralPath $projectDir
    try {
        $output = & dotnet build ModularSandbox.csproj --nologo -v q -clp:NoSummary 2>&1 | ForEach-Object { "$_" }
        $code = $LASTEXITCODE
    } finally { Pop-Location }
    [IO.File]::WriteAllLines($log, [string[]]$output)
    $warn = @($output | Where-Object { $_ -match ': warning ' }).Count
    $errs = @($output | Where-Object { $_ -match ': error ' }).Count
    Add-Result "build-$label" ($code -eq 0 -and $warn -eq 0 -and $errs -eq 0) "exit $code, $warn warnings, $errs errors ($log)"
}

function Test-Import([string]$projectDir, [string]$label) {
    if (Test-Path -LiteralPath (Join-Path $projectDir '.godot\imported')) { Add-Result "import-$label" $true 'already imported'; return }
    # --import is a Godot option, not a game argument: run it directly.
    $p = Start-Process -FilePath $Godot -ArgumentList ((@('--headless', '--path', $projectDir, '--import') | ForEach-Object { Quote $_ }) -join ' ') `
        -RedirectStandardOutput (Join-Path $RunDir "import_$label.out") -RedirectStandardError (Join-Path $RunDir "import_$label.err") -PassThru -NoNewWindow
    $null = $p.Handle
    $done = $p.WaitForExit(900 * 1000)
    Add-Result "import-$label" ($done -and (Test-Path -LiteralPath (Join-Path $projectDir '.godot\imported'))) "exit $(if ($done) { $p.ExitCode } else { 'timeout' })"
}

# Folders with a space and umlauts; returns the paths.
function New-PathSet([string]$label) {
    $base = Join-Path $RunDir "$label Sp${ae}ter $umlaut"
    $set = [pscustomobject]@{
        Base     = $base
        Saves    = Join-Path $base "Spielst${ae}nde ${oe}ffentlich"
        Mods     = Join-Path $base "Mods f${ue}r Tests"
        Config   = Join-Path $base "Server Konfig $umlaut"
        Settings = Join-Path $base "Einstellungen ${ue}\settings.json"
    }
    foreach ($d in @($set.Saves, $set.Mods, $set.Config, (Split-Path -Parent $set.Settings))) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
    Copy-Item -LiteralPath (Join-Path $Project 'tools\testmods\chain_base') -Destination (Join-Path $set.Mods 'chain_base') -Recurse -Force
    $settings = '{ "playerName": "Pr' + $ue + 'fer", "playerId": "c0000000000000000000000000000048", "limitFps": true, "fpsLimit": 30, "vSyncMode": 0, ' +
                '"masterVolume": 0, "musicVolume": 0, "autosaveMinutes": 5, "detailRange": 0, "shadows": false }'
    [IO.File]::WriteAllText($set.Settings, $settings, (New-Object Text.UTF8Encoding($false)))
    # Server config: a name with umlauts, short backup interval, status every 5 s.
    $cfg = '{ "name": "Pr' + $ue + 'fserver ' + $ae + '' + $oe + '' + $ue + '", "world": "Pr' + $ue + 'fwelt ' + $ae + '' + $oe + '' + $ue + '", "admins": [], ' +
           '"backupMinutes": 0.1, "backupsKept": 3, "statusLogSeconds": 5, "restoreCorrupt": true }'
    [IO.File]::WriteAllText((Join-Path $set.Config 'server.json'), $cfg, (New-Object Text.UTF8Encoding($false)))
    return $set
}

function Server-Args($set) {
    return @('--server', '--seed=48', '--size=2000', ('--port=' + (Get-FreeUdpPort)), '--bind=127.0.0.1',
             "--saves=$($set.Saves)", "--mods=$($set.Mods)", "--settings=$($set.Settings)",
             ('--config=' + (Join-Path $set.Config 'server.json')), "--quit-after=$Seconds", '--no-console', '--no-restart')
}

function Test-Server([string]$projectDir, [string]$label) {
    $set = New-PathSet $label
    $run = Invoke-Game $projectDir "server_$label" (Server-Args $set) ($Seconds + 240)
    $L = $run.Lines
    $root = First $L '^\[save\] root: '
    Add-Result "$label-saves" ($root -and $root.Contains($set.Saves)) "$root"
    $st = First $L '^\[settings\] loaded '
    Add-Result "$label-settings" ($st -and $st.Contains($set.Settings)) "$st"
    $mods = First $L '^\[mods\] \d+ active'
    $modsOk = $mods -and $mods.Contains('test.chain.base') -and ($mods.Replace('/', '\')).Contains($set.Mods)
    Add-Result "$label-mods" $modsOk "$mods"
    $cfg = First $L '^\[server\] config '
    Add-Result "$label-config" ($cfg -and $cfg.Contains($set.Config) -and $cfg.Contains("Pr${ue}fserver $ae$oe$ue")) "$cfg"
    $world = Get-ChildItem -LiteralPath $set.Saves -Directory -Filter 'World_*' | Select-Object -First 1
    $meta = if ($world) { Join-Path $world.FullName 'metadata.json' } else { '' }
    $metaOk = $world -and (Test-Path -LiteralPath $meta) -and ((ConvertFrom-Json ([IO.File]::ReadAllText($meta, [Text.Encoding]::UTF8))).name -eq "Pr${ue}fwelt $ae$oe$ue")
    Add-Result "$label-world" ([bool]$metaOk) "$(if ($world) { $world.FullName } else { 'no World_* folder' })"
    $status = @($L | Where-Object { $_ -match '^\[server\] status: ' }).Count
    Add-Result "$label-status" ($status -ge 2) "$status status lines"
    $stop = First $L '^\[server\] (stopping|stopped|saved)'
    $shutdown = First $L '^\[backup\] shutdown: '
    $zips = if ($world) { @(Get-ChildItem -LiteralPath (Join-Path $world.FullName 'backups') -Filter '*.zip' -ErrorAction SilentlyContinue) } else { @() }
    Add-Result "$label-shutdown" ($run.Exit -eq 0 -and $shutdown -and $zips.Count -ge 1) "exit $($run.Exit); $shutdown; $($zips.Count) zips; $stop"
    $bad = Get-BadLines $run
    Add-Result "$label-errors" ($bad.Count -eq 0) "$(if ($bad.Count) { $bad[0] } else { 'none' })"
    return [pscustomobject]@{ Set = $set; World = $world }
}

function Test-Restore([string]$projectDir, $first) {
    if (-not $first.World) { Add-Result 'restore' $false 'no world from the server run'; return }
    $cfgFile = Join-Path $first.World.FullName 'world_config.json'
    [IO.File]::WriteAllText($cfgFile, '{ "seed": "48", ', (New-Object Text.UTF8Encoding($false))) # cut off: damaged
    $run = Invoke-Game $projectDir 'server_restore' (Server-Args $first.Set) ($Seconds + 240)
    $L = $run.Lines + $run.Errors
    $damaged = First $L '\[server\] damaged save '
    $restored = First $L '\[server\] restored the newest healthy backup '
    $healthy = $false
    try { $null = [IO.File]::ReadAllText($cfgFile) | ConvertFrom-Json; $healthy = $true } catch { }
    Add-Result 'restore' ($damaged -and $restored -and $healthy -and $run.Exit -eq 0) "exit $($run.Exit); $restored"
}

# ---------------------------------------------------------------------------------------------------
if (-not $SkipBuild) { Test-Build $Project 'project' }
Test-Import $Project 'project'
$first = Test-Server $Project 'Server'
Test-Restore $Project $first

if ($Release) {
    $zipDir = Join-Path $RunDir "Release Pakete $umlaut"
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot 'make_release.ps1') -ProjectDir $Project -OutDir $zipDir | Out-Host
    $zip = Get-ChildItem -LiteralPath $zipDir -Filter 'ModularSandbox-*.zip' | Select-Object -First 1
    Add-Result 'release-zip' ([bool]$zip) "$(if ($zip) { $zip.FullName } else { 'no zip' })"
    if ($zip) {
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $target = Join-Path $RunDir "Installiert $umlaut"
        [IO.Compression.ZipFile]::ExtractToDirectory($zip.FullName, $target)
        $installed = Join-Path $target 'ModularSandbox'
        Test-Build $installed 'release'
        Test-Import $installed 'release'
        $null = Test-Server $installed 'Release'
    }
}

$failed = @($script:Results | Where-Object { -not $_.Ok })
Write-Host ''
Write-Host ("platform check: {0} checks, {1} failed" -f $script:Results.Count, $failed.Count)
foreach ($f in $failed) { Write-Host ("  FAILED {0}: {1}" -f $f.Name, $f.Detail) }
Write-Host "run folder: $RunDir"
if ($failed.Count) { exit 1 }
exit 0

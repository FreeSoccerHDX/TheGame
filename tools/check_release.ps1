<#
.SYNOPSIS
    0.49: checks the packages of tools\build_release.ps1 before they are published. Changes nothing outside WorkDir.

.DESCRIPTION
    - Contents of the Windows and the Linux zip: program, licences, world format, no tour, no example mods, no local paths.
    - Unpacks the Windows zip into a folder with spaces and an umlaut and starts the game with --self-check: menu, credits,
      new world, save, load (pictures check_*.png in WorkDir\pictures). Profile and settings live in WorkDir
      (APPDATA and LOCALAPPDATA of the started game point there).
    - A server and a client of the package talk to each other on 127.0.0.1.
    Exit code 0 only without a failed check.

.PARAMETER OutDir      The output folder of build_release.ps1.
.PARAMETER WorkDir     Empty or new folder. Default: %TEMP%\Gnomeworks-check.
.PARAMETER Port        UDP port of the server check.
#>
param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$WorkDir = (Join-Path ([System.IO.Path]::GetTempPath()) 'Gnomeworks-check'),
    [int]$Port = 31390
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$OutDir = (Resolve-Path -LiteralPath $OutDir).ProviderPath.TrimEnd('\')
if ((Test-Path -LiteralPath $WorkDir) -and @(Get-ChildItem -LiteralPath $WorkDir -Force).Count -gt 0) { throw "WorkDir is not empty: $WorkDir" }
New-Item -ItemType Directory -Force -Path $WorkDir | Out-Null
$WorkDir = (Resolve-Path -LiteralPath $WorkDir).ProviderPath.TrimEnd('\')
$script:Failed = 0
function Check([string]$What, [bool]$Ok, [string]$Detail = '') {
    if (-not $Ok) { $script:Failed++ }
    Write-Host ("[release] {0}: ok={1}{2}" -f $What, $Ok, $(if ($Detail) { " ($Detail)" } else { '' }))
}

# ---------------------------------------------------------------- contents
$version = $null
foreach ($p in @('windows', 'linux')) {
    $zipFile = Get-ChildItem -LiteralPath $OutDir -Filter "Gnomeworks-*-$p.zip" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if (-not $zipFile) { Write-Host "[release] no $p package in $OutDir"; continue }
    if ($p -eq 'windows') { $windowsZip = $zipFile.FullName }
    $zip = [System.IO.Compression.ZipFile]::OpenRead($zipFile.FullName)
    try {
        $names = @($zip.Entries | ForEach-Object { $_.FullName })
        foreach ($n in @('LICENSE.txt', 'THIRD_PARTY.txt', 'licenses/dotnet/LICENSE.TXT', 'licenses/dotnet/THIRD-PARTY-NOTICES.TXT', 'Gnomeworks.pck', 'release_manifest.txt')) {
            Check "$p has $n" ($names -contains "Gnomeworks/$n")
        }
        Check "$p has no mods folder" (@($names | Where-Object { $_ -like 'Gnomeworks/mods/*' }).Count -eq 0)
        $read = {
            param($name)
            $s = $zip.GetEntry("Gnomeworks/$name").Open()
            try { $m = New-Object System.IO.MemoryStream; $s.CopyTo($m); , $m.ToArray() } finally { $s.Dispose() }
        }
        $info = [System.Text.Encoding]::UTF8.GetString((& $read 'build_info.txt'))
        Check "$p build_info.txt names version and world format" ($info -match '(?m)^version=(\d+\.\d+\.\d+)$' -and $info -match '(?m)^worldformat=\d+$') ($info -replace '\s+', ' ')
        if ($info -match '(?m)^version=(\S+)$') { $version = $Matches[1] }
        # Names of the user or folders of the build machine must not be in the shipped code.
        $dll = @($names | Where-Object { $_ -match '/Gnomeworks\.dll$' })[0]
        $code = & $read $dll.Substring('Gnomeworks/'.Length)
        $ansi = [System.Text.Encoding]::GetEncoding(28591).GetString($code)
        $wide = [System.Text.Encoding]::Unicode.GetString($code)
        $found = @(@($env:USERNAME, $env:USERPROFILE, (Split-Path -Parent $PSScriptRoot)) | Where-Object { $_ -and $_.Length -ge 4 -and ($ansi.Contains($_) -or $wide.Contains($_)) })
        Check "$p game code names no local folder" ($found.Count -eq 0) "$($found.Count) found"
        Check "$p has no guided tour" (-not $wide.Contains('[auto] tour time') -and -not $ansi.Contains('RunTour'))
    } finally { $zip.Dispose() }
}
$notes = Join-Path $OutDir 'release_notes.md'
Check 'release_notes.md names the world format' ((Test-Path -LiteralPath $notes) -and ([System.IO.File]::ReadAllText($notes, [System.Text.Encoding]::UTF8) -match 'Weltformat: \d+'))

# ---------------------------------------------------------------- the Windows game
if ($windowsZip) {
    $umlaut = [string][char]0xFC
    $place = Join-Path $WorkDir "Spiel mit L${umlaut}cke"
    [System.IO.Compression.ZipFile]::ExtractToDirectory($windowsZip, $place)
    $game = Join-Path $place 'Gnomeworks'
    $exe = Join-Path $game 'Gnomeworks.console.exe'
    $installed = [Math]::Round((Get-ChildItem -LiteralPath $game -Recurse -File | Measure-Object Length -Sum).Sum / 1MB)
    Write-Host "[release] installed size: $installed MB"
    Copy-Item (Join-Path $PSScriptRoot 'test_window.cfg') (Join-Path $game 'override.cfg') # the window of the check takes no focus
    $saved = $env:APPDATA, $env:LOCALAPPDATA
    $env:APPDATA = Join-Path $WorkDir 'profile\Roaming'
    $env:LOCALAPPDATA = Join-Path $WorkDir 'profile\Local'
    New-Item -ItemType Directory -Force -Path $env:APPDATA, $env:LOCALAPPDATA | Out-Null
    function Start-Game([string[]]$Arguments, [string]$Log) {
        $quoted = $Arguments | ForEach-Object { if ($_ -match '\s') { '"' + $_ + '"' } else { $_ } }
        $p = Start-Process -FilePath $exe -ArgumentList $quoted -WorkingDirectory $game -NoNewWindow -PassThru -RedirectStandardOutput $Log -RedirectStandardError "$Log.err"
        $null = $p.Handle
        $p
    }
    # Ends a started game with its child (the console program starts the real one).
    function Stop-Game($p) { if (-not $p.HasExited) { & "$env:SystemRoot\System32\taskkill.exe" /PID $p.Id /T /F | Out-Null } }
    try {
        $log = Join-Path $WorkDir 'selfcheck.log'
        $run = Start-Game @('--position', '3000,2000', '--', "--self-check=$WorkDir\pictures", "--saves=$WorkDir\saves", "--settings=$WorkDir\settings.json") $log
        $peak = 0
        $until = (Get-Date).AddMinutes(8)
        while (-not $run.HasExited -and (Get-Date) -lt $until) {
            foreach ($child in @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$($run.Id)")) { $peak = [Math]::Max($peak, $child.PeakWorkingSetSize / 1024) }
            Start-Sleep -Milliseconds 700
        }
        $ended = $run.HasExited
        Stop-Game $run
        Select-String -LiteralPath $log -Pattern '^\[check\]' | ForEach-Object { Write-Host "  $($_.Line)" }
        Check 'self-check of the exported game' ($ended -and $run.ExitCode -eq 0) "exit code $($run.ExitCode), peak memory $([Math]::Round($peak)) MB"

        $server = Start-Game @('--headless', '--', '--server', '--world=Pruefung', "--port=$Port", '--bind=127.0.0.1', "--saves=$WorkDir\server", "--settings=$WorkDir\server.json", '--quit-after=120') (Join-Path $WorkDir 'server.log')
        try {
            $until = (Get-Date).AddSeconds(90)
            while (-not $server.HasExited -and (Get-Date) -lt $until -and -not (Select-String -LiteralPath (Join-Path $WorkDir 'server.log') -Pattern "$Port" -Quiet)) { Start-Sleep -Seconds 1 }
            $client = Start-Game @('--headless', '--', "--join=127.0.0.1:$Port", '--name=Anna', "--saves=$WorkDir\client", "--settings=$WorkDir\client.json") (Join-Path $WorkDir 'client.log')
            try {
                $joined = $false
                $until = (Get-Date).AddSeconds(90)
                while (-not $joined -and -not $server.HasExited -and (Get-Date) -lt $until) {
                    Start-Sleep -Seconds 1
                    $joined = Select-String -LiteralPath (Join-Path $WorkDir 'server.log') -Pattern 'Anna' -Quiet
                }
                Check 'a client joins the server of the package' ([bool]$joined)
            } finally { Stop-Game $client }
        } finally { Stop-Game $server }
    } finally { $env:APPDATA, $env:LOCALAPPDATA = $saved }
}
Write-Host "[release] $version : $script:Failed failed"
if ($script:Failed -gt 0) { exit 1 }
exit 0

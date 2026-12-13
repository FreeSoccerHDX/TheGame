@echo off
title Gnomeworks Server
rem Gnomeworks - dedizierter Server (Windows). Startet ModularSandbox.console.exe ohne Fenster als Server.
rem   "Server starten.cmd" [--config=C:\pfad\server.json] [--world=Name] [--port=7777] [--no-console] ...
rem Weitere Schalter: docs/SERVER.md. Stellt ein Admin mit /restore eine Sicherung wieder her, beendet sich der
rem Server mit Code 75 und dieses Skript startet ihn neu. Strg+C speichert die Welt und beendet den Server.
rem Fehlt das Spiel neben dieser Datei, laedt das Skript die passende Version von GitHub herunter:
rem   set MS_VERSION=0.35.0   bestimmte Version (sonst die neueste)
rem   set GITHUB_TOKEN=...    nur noetig, solange das Repository privat ist
rem   set MS_ZIP=D:\ModularSandbox-0.35.0-windows.zip   dieses Paket (Datei oder URL) statt GitHub
setlocal
cd /d "%~dp0"
set "MS_SELF=%~f0"
set "EXE=%~dp0ModularSandbox.console.exe"
if not exist "%EXE%" (
  powershell -NoProfile -ExecutionPolicy Bypass -Command "$s = [IO.File]::ReadAllText($env:MS_SELF); $m = '#' + 'POWERSHELL'; iex $s.Substring($s.LastIndexOf($m))"
  if errorlevel 1 (
    echo [start] Download fehlgeschlagen - bitte ModularSandbox-^<Version^>-windows.zip von
    echo         https://github.com/FreeSoccerHDX/TheGame/releases herunterladen und hier entpacken.
    pause
    exit /b 1
  )
)
:loop
"%EXE%" --headless -- --server --no-restart %*
set "CODE=%ERRORLEVEL%"
if "%CODE%"=="75" (
  echo [start] Sicherung wiederhergestellt - starte den Server neu ...
  goto loop
)
if not "%CODE%"=="0" (
  echo [start] Server beendet mit Code %CODE%.
  pause
)
exit /b %CODE%

#POWERSHELL - download of the Windows build (only runs when ModularSandbox.console.exe is missing)
$ErrorActionPreference = 'Stop'
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $repo = 'FreeSoccerHDX/TheGame'
    $dir = Split-Path -Parent $env:MS_SELF
    $self = Split-Path -Leaf $env:MS_SELF
    $ver = "$env:MS_VERSION".Trim()
    $api = if ($ver) { "https://api.github.com/repos/$repo/releases/tags/v$($ver.TrimStart('v'))" } else { "https://api.github.com/repos/$repo/releases/latest" }
    $token = if ($env:GITHUB_TOKEN) { $env:GITHUB_TOKEN } elseif ($env:GH_TOKEN) { $env:GH_TOKEN } else { $null }
    $headers = @{ 'User-Agent' = 'ModularSandbox-Server'; 'Accept' = 'application/vnd.github+json' }
    if ($token) { $headers['Authorization'] = "Bearer $token" }
    if (-not $env:MS_ZIP) { Write-Host "[start] Spiel fehlt in $dir - frage GitHub nach der Version ($(if ($ver) { $ver } else { 'neueste' })) ..." }
    $ProgressPreference = 'SilentlyContinue' # the progress bar of Invoke-WebRequest slows the download down a lot
    $zip = Join-Path ([IO.Path]::GetTempPath()) ('ms_download_' + [guid]::NewGuid().ToString('N') + '.zip')
    $name = $null
    if ($env:MS_ZIP) {
        # A given package (file or URL) instead of GitHub, e.g. a mirror or a test build.
        $name = Split-Path -Leaf $env:MS_ZIP
        Write-Host "[start] Verwende $env:MS_ZIP ..."
        if (Test-Path -LiteralPath $env:MS_ZIP) { Copy-Item -LiteralPath $env:MS_ZIP -Destination $zip }
        else { Invoke-WebRequest -Uri $env:MS_ZIP -Headers @{ 'User-Agent' = 'ModularSandbox-Server' } -OutFile $zip -UseBasicParsing }
    } else {
        $release = Invoke-RestMethod -Uri $api -Headers $headers -UseBasicParsing
        $asset = @($release.assets | Where-Object { $_.name -like 'ModularSandbox-*-windows.zip' })[0]
        if (-not $asset) { throw "Das Release $($release.tag_name) hat kein Windows-Paket (ModularSandbox-<Version>-windows.zip)." }
        $name = $asset.name
        Write-Host ("[start] Lade {0} ({1:N1} MB) ..." -f $asset.name, ($asset.size / 1MB))
        $get = @{ 'User-Agent' = 'ModularSandbox-Server'; 'Accept' = 'application/octet-stream' }
        if ($token) { $get['Authorization'] = "Bearer $token"; $url = $asset.url } else { $url = $asset.browser_download_url }
        Invoke-WebRequest -Uri $url -Headers $get -OutFile $zip -UseBasicParsing
    }
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('ms_unpack_' + [guid]::NewGuid().ToString('N'))
    Expand-Archive -LiteralPath $zip -DestinationPath $tmp
    $root = Join-Path $tmp 'ModularSandbox'
    if (-not (Test-Path -LiteralPath $root)) { $root = $tmp }
    # Everything except this running script (cmd.exe reads its batch file while it runs).
    Get-ChildItem -LiteralPath $root -Force | Where-Object { $_.Name -ne $self } | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $dir -Recurse -Force }
    Remove-Item -LiteralPath $tmp -Recurse -Force
    Remove-Item -LiteralPath $zip -Force
    if (-not (Test-Path -LiteralPath (Join-Path $dir 'ModularSandbox.console.exe'))) { throw "Das Paket $name enthielt kein ModularSandbox.console.exe." }
    Write-Host "[start] $name entpackt nach $dir."
    exit 0
} catch {
    Write-Host ('[start] Fehler: ' + $_.Exception.Message) -ForegroundColor Red
    if ("$($_.Exception.Message)" -match '404') { Write-Host '[start] (404: kein Release mit Windows-Paket, oder das Repository ist privat - dann GITHUB_TOKEN setzen.)' }
    exit 1
}

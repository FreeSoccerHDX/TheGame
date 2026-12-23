@echo off
title Gnomeworks Server
rem Gnomeworks - dedizierter Server (Windows). Startet Gnomeworks.console.exe ohne Fenster als Server.
rem   "Server starten.cmd" [--config=C:\pfad\server.json] [--world=Name] [--port=7777] [--no-console] ...
rem Welten, server.json, Mods und Logs liegen im Ordner "Server" neben dieser Datei (--data-dir=... aendert ihn).
rem Weitere Schalter: docs/SERVER.md. Stellt ein Admin mit /restore eine Sicherung wieder her, beendet sich der
rem Server mit Code 75 und dieses Skript startet ihn neu. Strg+C speichert die Welt und beendet den Server.
rem Fehlt das Spiel neben dieser Datei, laedt das Skript die passende Version von GitHub herunter:
rem   set GW_VERSION=0.35.0   bestimmte Version (sonst die neueste)
rem   set GITHUB_TOKEN=...    nur noetig, solange das Repository privat ist
rem   set GW_ZIP=D:\Gnomeworks-0.35.0-windows.zip   dieses Paket (Datei oder URL) statt GitHub (ohne Pruefsumme)
rem Ein Download von GitHub wird gegen seine SHA-256-Pruefsumme geprueft.
rem
rem Gnomeworks - dedicated server (Windows). Runs Gnomeworks.console.exe without a window. Worlds, server.json, mods and
rem logs are in the folder "Server" next to this file (--data-dir=... changes it). If the game is missing, the script
rem downloads it from GitHub and checks its SHA-256 checksum (GW_VERSION, GITHUB_TOKEN, GW_ZIP: see above).
rem Ctrl+C saves the world and stops the server.
rem Language of the messages: German on a German Windows, else English; set GW_LANG=de or en overrides it.
setlocal
if not defined GW_LANG for /f %%l in ('powershell -NoProfile -Command "(Get-UICulture).TwoLetterISOLanguageName" ^<nul') do set "GW_LANG=%%l"
if not defined GW_LANG set "GW_LANG=en"
if /i "%GW_LANG:~0,2%"=="de" (set "GW_LANG=de") else set "GW_LANG=en"
cd /d "%~dp0"
set "GW_SELF=%~f0"
set "EXE=%~dp0Gnomeworks.console.exe"
if not exist "%EXE%" (
  powershell -NoProfile -ExecutionPolicy Bypass -Command "$s = [IO.File]::ReadAllText($env:GW_SELF); $m = '#' + 'POWERSHELL'; iex $s.Substring($s.LastIndexOf($m))"
  if errorlevel 1 (
    call :say "Download fehlgeschlagen - bitte das Paket Gnomeworks-...-windows.zip herunterladen und hier entpacken:" "Download failed - please download the package Gnomeworks-...-windows.zip and unpack it here:"
    echo         https://github.com/FreeSoccerHDX/TheGame/releases
    pause
    exit /b 1
  )
)
call :say "Web-Verwaltung: http://127.0.0.1:7780/ im Browser auf diesem Rechner (Token: Server\server.json, webAdmin.token)." "Web administration: http://127.0.0.1:7780/ in a browser on this computer (token: Server\server.json, webAdmin.token)."
:loop
"%EXE%" --headless -- --server --no-restart "--data-dir=%~dp0Server" %*
set "CODE=%ERRORLEVEL%"
if "%CODE%"=="75" (
  call :say "Neustart angefordert (Sicherung oder Web-Verwaltung) - starte den Server neu ..." "Restart requested (backup or web administration) - starting the server again ..."
  goto loop
)
if not "%CODE%"=="0" (
  call :say "Server beendet mit Code %CODE%." "Server ended with code %CODE%."
  pause
)
exit /b %CODE%

rem call :say "German" "English"
:say
if "%GW_LANG%"=="de" goto say_de
echo [start] %~2
exit /b 0
:say_de
echo [start] %~1
exit /b 0

#POWERSHELL - download of the Windows build (only runs when Gnomeworks.console.exe is missing)
$ErrorActionPreference = 'Stop'
function Get-Text([string]$German, [string]$English) { if ($env:GW_LANG -eq 'de') { $German } else { $English } }
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $repo = 'FreeSoccerHDX/TheGame'
    $dir = Split-Path -Parent $env:GW_SELF
    $self = Split-Path -Leaf $env:GW_SELF
    $ver = "$env:GW_VERSION".Trim()
    $api = if ($ver) { "https://api.github.com/repos/$repo/releases/tags/v$($ver.TrimStart('v'))" } else { "https://api.github.com/repos/$repo/releases/latest" }
    $token = if ($env:GITHUB_TOKEN) { $env:GITHUB_TOKEN } elseif ($env:GH_TOKEN) { $env:GH_TOKEN } else { $null }
    $headers = @{ 'User-Agent' = 'Gnomeworks-Server'; 'Accept' = 'application/vnd.github+json' }
    if ($token) { $headers['Authorization'] = "Bearer $token" }
    if (-not $env:GW_ZIP) { Write-Host "[start] $(Get-Text "Spiel fehlt in $dir - frage GitHub nach der Version" "No game in $dir - asking GitHub for the version") ($(if ($ver) { $ver } else { Get-Text 'neueste' 'latest' })) ..." }
    $ProgressPreference = 'SilentlyContinue' # the progress bar of Invoke-WebRequest slows the download down a lot
    $zip = Join-Path ([IO.Path]::GetTempPath()) ('gw_download_' + [guid]::NewGuid().ToString('N') + '.zip')
    $name = $null
    if ($env:GW_ZIP) {
        # A given package (file or URL) instead of GitHub, e.g. a mirror or a test build.
        $name = Split-Path -Leaf $env:GW_ZIP
        Write-Host "[start] $(Get-Text 'Verwende' 'Using') $env:GW_ZIP ..."
        if (Test-Path -LiteralPath $env:GW_ZIP) { Copy-Item -LiteralPath $env:GW_ZIP -Destination $zip }
        else { Invoke-WebRequest -Uri $env:GW_ZIP -Headers @{ 'User-Agent' = 'Gnomeworks-Server' } -OutFile $zip -UseBasicParsing }
    } else {
        $release = Invoke-RestMethod -Uri $api -Headers $headers -UseBasicParsing
        $asset = @($release.assets | Where-Object { $_.name -like 'Gnomeworks-*-windows.zip' })[0]
        if (-not $asset) { throw (Get-Text "Das Release $($release.tag_name) hat kein Windows-Paket (Gnomeworks-<Version>-windows.zip)." "The release $($release.tag_name) has no Windows package (Gnomeworks-<version>-windows.zip).") }
        $name = $asset.name
        Write-Host ("[start] {0} {1} ({2:N1} MB) ..." -f (Get-Text 'Lade' 'Downloading'), $asset.name, ($asset.size / 1MB))
        $get = @{ 'User-Agent' = 'Gnomeworks-Server'; 'Accept' = 'application/octet-stream' }
        if ($token) { $get['Authorization'] = "Bearer $token"; $url = $asset.url } else { $url = $asset.browser_download_url }
        Invoke-WebRequest -Uri $url -Headers $get -OutFile $zip -UseBasicParsing
        # 0.42: the SHA-256 that GitHub gives for the asset (else from the release's SHA256SUMS); a wrong one stops here.
        $want = if ("$($asset.digest)" -like 'sha256:*') { "$($asset.digest)".Substring(7) } else { $null }
        $sumsAsset = @($release.assets | Where-Object { $_.name -eq 'SHA256SUMS' })[0]
        if (-not $want -and $sumsAsset) {
            $sumsUrl = if ($token) { $sumsAsset.url } else { $sumsAsset.browser_download_url }
            $sumsText = [Text.Encoding]::UTF8.GetString((Invoke-WebRequest -Uri $sumsUrl -Headers $get -UseBasicParsing).Content)
            $want = @($sumsText -split "`n" | Where-Object { $_ -match ('^([0-9a-fA-F]{64}) [ *]' + [regex]::Escape($name) + '\s*$') } | ForEach-Object { $_.Substring(0, 64) })[0]
        }
        if (-not $want) { throw (Get-Text "GitHub nennt keine Pruefsumme fuer $name. Ohne Pruefung: set GW_ZIP=<URL des Pakets>" "GitHub gives no checksum for $name. Without a check: set GW_ZIP=<URL of the package>") }
        $have = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
        if ($have -ne $want.ToUpperInvariant()) { Remove-Item -LiteralPath $zip -Force; throw (Get-Text "Pruefsumme falsch: $name ist beschaedigt oder nicht das veroeffentlichte Paket." "Wrong checksum: $name is damaged or not the published package.") }
        Write-Host "[start] $(Get-Text 'Pruefsumme stimmt' 'Checksum is right') (SHA-256)."
    }
    $tmp = Join-Path ([IO.Path]::GetTempPath()) ('gw_unpack_' + [guid]::NewGuid().ToString('N'))
    Expand-Archive -LiteralPath $zip -DestinationPath $tmp
    $root = Join-Path $tmp 'Gnomeworks'
    if (-not (Test-Path -LiteralPath $root)) { $root = $tmp }
    # Everything except this running script (cmd.exe reads its batch file while it runs).
    Get-ChildItem -LiteralPath $root -Force | Where-Object { $_.Name -ne $self } | ForEach-Object { Copy-Item -LiteralPath $_.FullName -Destination $dir -Recurse -Force }
    Remove-Item -LiteralPath $tmp -Recurse -Force
    Remove-Item -LiteralPath $zip -Force
    if (-not (Test-Path -LiteralPath (Join-Path $dir 'Gnomeworks.console.exe'))) { throw (Get-Text "Das Paket $name enthielt kein Gnomeworks.console.exe." "The package $name contained no Gnomeworks.console.exe.") }
    Write-Host "[start] $(Get-Text "$name entpackt nach $dir." "$name unpacked to $dir.")"
    exit 0
} catch {
    Write-Host ('[start] ' + (Get-Text 'Fehler: ' 'Error: ') + $_.Exception.Message) -ForegroundColor Red
    if ("$($_.Exception.Message)" -match '404') { Write-Host ('[start] ' + (Get-Text '(404: kein Release mit Windows-Paket, oder das Repository ist privat - dann GITHUB_TOKEN setzen.)' '(404: no release with a Windows package, or the repository is private - then set GITHUB_TOKEN.)')) }
    exit 1
}

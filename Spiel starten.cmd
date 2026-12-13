@echo off
title Gnomeworks
rem Starts the game with Godot 4.7.2 .NET from the default install folder.
rem First start after changes: imports assets and builds the C# code.
setlocal
set "GODOT=%LOCALAPPDATA%\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe"
if not exist "%GODOT%" (
  echo Godot 4.7.2 .NET nicht gefunden: %GODOT%
  echo Pfad in dieser Datei anpassen.
  pause
  exit /b 1
)
cd /d "%~dp0"
if not exist ".godot\imported" "%GODOT%" --headless --path . --import
dotnet build ModularSandbox.csproj --nologo -v q || (pause & exit /b 1)
start "" "%GODOT%" --path .

@echo off
title Gnomeworks - Editor
rem Opens the project in the Godot 4.7.2 .NET editor.
setlocal
set "GODOT=%LOCALAPPDATA%\Programs\Godot\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64.exe"
if not exist "%GODOT%" (
  echo Godot 4.7.2 .NET nicht gefunden: %GODOT%
  pause
  exit /b 1
)
start "" "%GODOT%" --editor --path "%~dp0."

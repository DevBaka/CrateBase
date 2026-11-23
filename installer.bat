@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install-cratebase.ps1" %*
if errorlevel 1 (
  echo Installation nicht abgeschlossen. Details stehen oben.
  pause
  exit /b 1
)

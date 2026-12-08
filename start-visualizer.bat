@echo off
setlocal
set "visual_python=%LOCALAPPDATA%\Cratebase\bootstrap\python\Scripts\python.exe"
if not exist "%visual_python%" set "visual_python=python.exe"
"%visual_python%" "%~dp0scripts\visualizer_preview.py" %*
if errorlevel 1 pause

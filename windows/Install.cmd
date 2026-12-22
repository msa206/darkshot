@echo off
rem Installs Darkshot, or updates it. The work is done by Install.ps1, which Windows does not run with a double-click.
if not exist "%~dp0Install.ps1" (
    echo Unzip everything first: right-click the zip, then Extract All. Then open Install in the new folder.
    pause
    exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install.ps1"
if errorlevel 1 pause

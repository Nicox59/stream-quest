@echo off
setlocal
cd /d "%~dp0"

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install-quest-web-cast-autostart.ps1"
if errorlevel 1 pause

endlocal

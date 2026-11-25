@echo off
setlocal
title Actualizar Quest Web Cast
cd /d "%~dp0"

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start-quest-web-cast.ps1" -Reinstall
if errorlevel 1 pause

endlocal

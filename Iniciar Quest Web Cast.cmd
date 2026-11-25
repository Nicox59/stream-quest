@echo off
setlocal
title Quest Web Cast
cd /d "%~dp0"

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\start-quest-web-cast.ps1"
if errorlevel 1 (
    echo.
    echo No se pudo iniciar Quest Web Cast.
    echo Verifica que el Quest este conectado por USB y autorizado.
    pause
)

endlocal

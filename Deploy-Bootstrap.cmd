@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Deploy-VpsBootstrap.ps1"
if errorlevel 1 echo Bootstrap update failed. Keep the error output above.
pause

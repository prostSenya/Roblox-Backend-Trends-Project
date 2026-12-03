@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Deploy-VpsCatalogStatistics.ps1"
if errorlevel 1 echo Statistics update failed. Keep the error output above.
pause

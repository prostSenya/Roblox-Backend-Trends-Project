@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Deploy-VpsStatisticsScheduling.ps1"
set "updateExit=%errorlevel%"
if not "%updateExit%"=="0" echo Statistics scheduling update failed. Keep the error output above.
pause
exit /b %updateExit%

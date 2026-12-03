@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Deploy-VpsCatalogRead.ps1"
set "updateExit=%errorlevel%"
if not "%updateExit%"=="0" echo Catalog read update failed. Keep the error output above.
pause
exit /b %updateExit%

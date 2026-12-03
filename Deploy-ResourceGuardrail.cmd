@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\Deploy-VpsResourceGuardrail.ps1"
if errorlevel 1 echo Resource guardrail failed. Keep the output above; the updater attempts automatic rollback.
pause

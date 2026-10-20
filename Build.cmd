@echo off
setlocal EnableExtensions
pushd "%~dp0"
echo === Roblox Trends: build ===
where dotnet >nul 2>&1
if errorlevel 1 (
  echo [ERROR] dotnet was not found in PATH.
  set "taskExitCode=9009"
  goto finished
)
echo Installed SDK versions:
dotnet --list-sdks
echo.
dotnet restore Roblox.Trends.Desktop.slnx
if errorlevel 1 goto failed
dotnet build Roblox.Trends.Desktop.slnx -c Release --no-restore --nologo
if errorlevel 1 goto failed
set "taskExitCode=0"
goto finished
:failed
set "taskExitCode=%ERRORLEVEL%"
:finished
echo.
echo === Build exited with code %taskExitCode% ===
pause
popd
exit /b %taskExitCode%

@echo off
setlocal EnableExtensions
pushd "%~dp0"
echo === Roblox Trends backend: build ===
where dotnet >nul 2>&1
if errorlevel 1 (
  echo [ERROR] dotnet was not found in PATH.
  set "taskExitCode=9009"
  goto finished
)
echo Installed SDK versions:
dotnet --list-sdks
echo.
dotnet restore RobloxTrendsWebApi.sln --locked-mode -m:1
if errorlevel 1 goto failed
echo Cleaning generated outputs, including manifests from the former browser UI...
dotnet clean RobloxTrendsWebApi.sln -c Release --nologo -m:1
if errorlevel 1 goto failed
dotnet build RobloxTrendsWebApi.sln -c Release --no-restore --nologo -m:1 --disable-build-servers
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

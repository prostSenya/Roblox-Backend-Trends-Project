@echo off
setlocal EnableExtensions
pushd "%~dp0"
echo === Roblox Trends backend: local API ===
echo Working folder: %CD%
echo.
where dotnet >nul 2>&1
if errorlevel 1 (
  echo [ERROR] dotnet was not found in PATH. Install a .NET 10 SDK.
  set "taskExitCode=9009"
  goto finished
)
echo Installed SDK versions:
dotnet --list-sdks
echo.
echo Running the loopback API. Open the separate WinForms client to connect.
echo.
dotnet run --project "RobloxTrendsWebApi/RobloxTrendsWebApi.csproj" --configuration Release --no-launch-profile -- --RobloxTrends:LocalDesktop true %*
set "taskExitCode=%ERRORLEVEL%"
:finished
echo.
echo === Application exited with code %taskExitCode% ===
echo If an error occurred, copy the text above or send this log:
echo   Configure ConnectionStrings__Trends and apply the managed schema before use.
echo.
pause
popd
exit /b %taskExitCode%

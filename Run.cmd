@echo off
setlocal EnableExtensions
pushd "%~dp0"
echo === Roblox Trends: diagnostic launcher ===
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
echo Running the desktop app (the output remains visible after exit)...
echo.
dotnet run --project "src/Roblox.Trends.Desktop/Roblox.Trends.Desktop.csproj" --configuration Release
set "taskExitCode=%ERRORLEVEL%"
:finished
echo.
echo === Application exited with code %taskExitCode% ===
echo If an error occurred, copy the text above or send this log:
echo   %LOCALAPPDATA%\RobloxTrends\logs\desktop-startup.log
echo.
pause
popd
exit /b %taskExitCode%

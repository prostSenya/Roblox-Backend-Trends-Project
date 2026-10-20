@echo off
setlocal EnableExtensions
rem Build from the SAME repository. The output contains compiled binaries, not source code.
cd /d "%~dp0"
set "ROOT=%CD%"
set "DEST=%ROOT%\artifacts\RobloxTrends-win-x64"

where dotnet >nul 2>&1
if errorlevel 1 goto NoSdk

for /f "tokens=*" %%V in ('dotnet --list-sdks ^| findstr /b "10.0."') do set "SDK10=%%V"
if not defined SDK10 goto NoSdk

if not exist "RobloxTrendsLauncher.exe" goto NoLauncher

echo.
echo [1/4] Building and publishing API (self-contained, single-file)...
dotnet publish "RobloxTrendsWebApi\RobloxTrendsWebApi.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -o "%DEST%\app\api"
if errorlevel 1 goto Failed

echo.
echo [2/4] Building and publishing worker (collection, scheduler, cleanup)...
dotnet publish "src\Roblox.Trends.Worker\Roblox.Trends.Worker.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false -o "%DEST%\app\worker"
if errorlevel 1 goto Failed

echo.
echo [3/4] Copying launcher and migration bundle...
if not exist "%DEST%\db" mkdir "%DEST%\db"
copy /Y "RobloxTrendsLauncher.exe" "%DEST%\RobloxTrends.exe" >nul
if errorlevel 1 goto Failed
copy /Y "src\Roblox.Trends.Infrastructure.Persistence\Migrations\deploy.sql" "%DEST%\db\deploy.sql" >nul
if errorlevel 1 goto Failed
copy /Y "RELEASE_README.md" "%DEST%\README.md" >nul
if errorlevel 1 goto Failed

if not exist "%DEST%\app\api\wwwroot\discovery-lab\index.html" (
    echo ERROR: UI static files were not published.
    goto Failed
)
if not exist "%DEST%\app\api\wwwroot\app\index.html" (
    echo ERROR: Dashboard UI static files were not published.
    goto Failed
)
if not exist "%DEST%\app\api\wwwroot\app\main.mjs" goto Failed
if not exist "%DEST%\app\api\wwwroot\app\data.mjs" goto Failed
if not exist "%DEST%\app\api\wwwroot\app\styles.css" goto Failed
if not exist "%DEST%\app\api\RobloxTrendsWebApi.exe" goto Failed
if not exist "%DEST%\app\worker\Roblox.Trends.Worker.exe" goto Failed

echo.
echo [4/4] Release ready:
echo   %DEST%
echo.
echo Double-click RobloxTrends.exe in that folder after PostgreSQL setup.
explorer "%DEST%"
pause
exit /b 0

:NoSdk
echo ERROR: .NET 10 SDK is required ONLY to create the release.
echo https://dotnet.microsoft.com/download/dotnet/10.0
pause
exit /b 1
:NoLauncher
echo ERROR: RobloxTrendsLauncher.exe is missing from the repository root.
echo Restore the launcher binary from the changes package.
pause
exit /b 1
:Failed
echo.
echo ERROR: Release build failed. See errors above.
pause
exit /b 1

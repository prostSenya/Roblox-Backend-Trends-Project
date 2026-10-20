@echo off
setlocal EnableExtensions
cd /d "%~dp0"
set "ROOT=%CD%"
set "DEST=%ROOT%\artifacts\RobloxTrends-backend-win-x64"
if not "%~1"=="" set "DEST=%~f1"

where dotnet >nul 2>&1
if errorlevel 1 goto NoSdk
if exist "%DEST%" (
    echo ERROR: Output already exists. Choose a new empty path: Build-Release.cmd PATH
    exit /b 1
)

echo [1/5] Restoring locked self-contained runtime graphs...
dotnet restore "RobloxTrendsWebApi\RobloxTrendsWebApi.csproj" -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true --locked-mode -m:1 --disable-build-servers
if errorlevel 1 goto Failed
dotnet restore "src\Roblox.Trends.Worker\Roblox.Trends.Worker.csproj" -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true --locked-mode -m:1 --disable-build-servers
if errorlevel 1 goto Failed

echo [2/5] Publishing backend API...
dotnet publish "RobloxTrendsWebApi\RobloxTrendsWebApi.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false --no-restore -o "%DEST%\app\api" -m:1 --disable-build-servers
if errorlevel 1 goto Failed

echo [3/5] Publishing backend worker...
dotnet publish "src\Roblox.Trends.Worker\Roblox.Trends.Worker.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishTrimmed=false -p:DebugType=None -p:DebugSymbols=false --no-restore -o "%DEST%\app\worker" -m:1 --disable-build-servers
if errorlevel 1 goto Failed

echo [4/5] Copying the managed schema and backend instructions...
if not exist "%DEST%\db" mkdir "%DEST%\db"
copy /Y "src\Roblox.Trends.Infrastructure.Persistence\Migrations\deploy.sql" "%DEST%\db\deploy.sql" >nul
if errorlevel 1 goto Failed
copy /Y "RELEASE_README.md" "%DEST%\README.md" >nul
if errorlevel 1 goto Failed

echo [5/5] Checking the API-only package boundary...
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\scripts\Test-BackendPackage.ps1" -Path "%DEST%"
if errorlevel 1 goto Failed

echo Backend release ready: %DEST%
echo Run API and required worker roles with your server configuration.
echo Connect the separate WinForms client to the API.
exit /b 0

:NoSdk
echo ERROR: .NET 10 SDK is required to build the backend package.
exit /b 1
:Failed
echo ERROR: Backend release build or boundary check failed. The partial output is preserved for diagnosis.
exit /b 1

@echo off
setlocal
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
    echo .NET 10 SDK is required. Open README.md for setup instructions.
    pause
    exit /b 1
)
dotnet run --project "%~dp0src\WebGame.Collector\WebGame.Collector.csproj" --configuration Release -- --output "%~dp0captures" --profile "%~dp0browser-profile" --manifest "%~dp0analysis\baidu-121549018\resource-download-index.jsonl"
if errorlevel 1 (
    echo Collector failed. Review the error above.
    pause
)

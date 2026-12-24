@echo off
setlocal
cd /d "%~dp0"
dotnet run --project "%~dp0src\WebGame.Server\WebGame.Server.csproj" --configuration Release
if errorlevel 1 pause

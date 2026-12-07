@echo off
setlocal EnableExtensions DisableDelayedExpansion
chcp 65001 >nul 2>nul
cd /d "%~dp0"
title WebGame

set "ROOT=%~dp0"
rem Remove the trailing backslash so paths stay readable in messages.
if "%ROOT:~-1%"=="\" set "ROOT=%ROOT:~0,-1%"
set "ANALYSIS=%ROOT%\analysis\baidu-121549018"
set "CAPTURE=%ROOT%\captures"
set "CONFIG=%ROOT%\src\WebGame.Server\config.ini"
set "MANIFEST=%ANALYSIS%\resource-download-index.jsonl"
set "MANIFEST_LOG=%ANALYSIS%\manifest-generation.log"
set "MESSAGES=%ROOT%\tools\Show-Message.cmd"

echo ============================================================
call "%MESSAGES%" BANNER_IMPORT
echo ============================================================
call "%MESSAGES%" LABEL_PROJECT
echo   %ROOT%
call "%MESSAGES%" LABEL_CAPTURE
echo   %CAPTURE%
call "%MESSAGES%" LABEL_MANIFEST
echo   %MANIFEST%
echo.

rem Check Node.js before running any extraction script.
call "%ROOT%\tools\Find-Node.cmd"
if errorlevel 1 (
    call "%MESSAGES%" ERR_NODE
    call "%MESSAGES%" ERR_NODE_TRIED
    goto :fail
)
node -e "const major=Number(process.versions.node.split('.')[0]); if(major<18){process.exit(1)}"
if errorlevel 1 goto :fail

rem Check the .NET 10 SDK used to build the collector.
where dotnet >nul 2>nul
if errorlevel 1 (
    call "%MESSAGES%" ERR_DOTNET
    goto :fail
)
dotnet --list-sdks | findstr /R /C:"^10\." >nul
if errorlevel 1 (
    call "%MESSAGES%" ERR_DOTNET10
    goto :fail
)

rem PowerShell is used to update [Resources] without rewriting the whole file.
where powershell >nul 2>nul
if errorlevel 1 (
    call "%MESSAGES%" ERR_POWERSHELL
    goto :fail
)

rem A capture session is required; extraction reads captures/objects and session logs.
if not exist "%CAPTURE%" (
    call "%MESSAGES%" ERR_CAPTURE
    echo   %CAPTURE%
    call "%MESSAGES%" HINT_CAPTURE_IMPORT
    goto :fail
)
dir /b /ad "%CAPTURE%\session-*" >nul 2>nul
if errorlevel 1 (
    call "%MESSAGES%" ERR_SESSION
    call "%MESSAGES%" HINT_SESSION_IMPORT
    goto :fail
)

rem The extractor is pinned to the fixed client version; verify its input objects early.
set "MISSING="
if not exist "%CAPTURE%\objects\95\9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js" set "MISSING=%CAPTURE%\objects\95\9589ea2b96a06fcff0190e214b810ad210505ecf9a4909e9cb911628e846cf03.js"
if not exist "%CAPTURE%\objects\8e\8e275d292b0a0a3d9b0bc625ecd69220c6d95fcaa6bdf488b7f25d52d74fdee6.cfg" if not defined MISSING set "MISSING=%CAPTURE%\objects\8e\8e275d292b0a0a3d9b0bc625ecd69220c6d95fcaa6bdf488b7f25d52d74fdee6.cfg"
if not exist "%CAPTURE%\objects\8f\8f961cc9a5aec2f17b52b34815ac445a941ecb99bf1d8bbbf1d00b5988b14be6.cfg" if not defined MISSING set "MISSING=%CAPTURE%\objects\8f\8f961cc9a5aec2f17b52b34815ac445a941ecb99bf1d8bbbf1d00b5988b14be6.cfg"
if not exist "%CAPTURE%\objects\03\039fc2d85e3ec7f4cdf2cb16d5b782bdb5a8459e8a054d68fef3a850691a5533.data" if not defined MISSING set "MISSING=%CAPTURE%\objects\03\039fc2d85e3ec7f4cdf2cb16d5b782bdb5a8459e8a054d68fef3a850691a5533.data"
rem Missing objects usually mean the pinned client did not finish loading or a different version was captured.
if defined MISSING (
    call "%MESSAGES%" ERR_FIXED
    echo   %MISSING%
    call "%MESSAGES%" HINT_FIXED
    call "%MESSAGES%" HINT_FIXED_OTHER
    goto :fail
)

call "%MESSAGES%" STEP_BUILD_IMPORT
call "%MESSAGES%" HINT_BUILD
dotnet build "%ROOT%\src\WebGame.Collector\WebGame.Collector.csproj" --configuration Release
if errorlevel 1 goto :manifest_failed

echo.
call "%MESSAGES%" STEP_MANIFEST_IMPORT
call "%MESSAGES%" HINT_MANIFEST
call "%MESSAGES%" HINT_KEEP_OPEN
call "%MESSAGES%" LABEL_LOG
echo   %MANIFEST_LOG%
echo.
dotnet run --project "%ROOT%\src\WebGame.Collector\WebGame.Collector.csproj" --configuration Release --no-build -- --manifest-only --output "%CAPTURE%" --manifest "%MANIFEST%"
if errorlevel 1 goto :manifest_failed
goto :manifest_ready

:manifest_failed
call "%MESSAGES%" WARN_MANIFEST
rem Reuse an existing manifest when possible; otherwise stop with the manual fallback.
if not exist "%MANIFEST%" goto :manifest_missing
for %%A in ("%MANIFEST%") do set "MANIFEST_SIZE=%%~zA"
if not defined MANIFEST_SIZE goto :manifest_missing
if "%MANIFEST_SIZE%"=="0" goto :manifest_missing
call "%MESSAGES%" WARN_MANIFEST_KEEP
echo   %MANIFEST_LOG%
goto :manifest_ready

:manifest_missing
call "%MESSAGES%" ERR_MANIFEST_NONE
call "%MESSAGES%" HINT_MANIFEST_MANUAL
call "%MESSAGES%" LABEL_LOG
echo   %MANIFEST_LOG%
goto :fail

:manifest_ready
for %%A in ("%MANIFEST%") do set "MANIFEST_SIZE=%%~zA"
if not defined MANIFEST_SIZE goto :manifest_missing
if "%MANIFEST_SIZE%"=="0" goto :manifest_missing
call "%MESSAGES%" MANIFEST_READY
call "%MESSAGES%" LABEL_SIZE
echo   %MANIFEST_SIZE%

call "%MESSAGES%" STEP_EXTRACT_IMPORT
node "%ANALYSIS%\extract-configs.mjs"
if errorlevel 1 (
    call "%MESSAGES%" ERR_EXTRACT
    call "%MESSAGES%" HINT_EXTRACT
    goto :fail
)

rem Detect the resource origin from the capture index; failures keep the current config.
set "RESOURCE_BASE_URL="
for /f "usebackq delims=" %%U in (`powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\tools\Get-ResourceBaseUrl.ps1" -CacheIndex "%CAPTURE%\cache-index.jsonl" -Manifest "%MANIFEST%"`) do set "RESOURCE_BASE_URL=%%U"
if defined RESOURCE_BASE_URL (
    call "%MESSAGES%" LABEL_RESOURCE
    echo   %RESOURCE_BASE_URL%
) else (
    call "%MESSAGES%" WARN_RESOURCE
)

call "%MESSAGES%" STEP_CONFIG_IMPORT
call :update_config "%CONFIG%"
if errorlevel 1 goto :fail
rem Update existing build output configs as well, preserving their DB settings.
if exist "%ROOT%\src\WebGame.Server\bin\Release\net10.0-windows\config.ini" call :update_config "%ROOT%\src\WebGame.Server\bin\Release\net10.0-windows\config.ini"
if errorlevel 1 goto :fail
if exist "%ROOT%\src\WebGame.Server\bin\Debug\net10.0-windows\config.ini" call :update_config "%ROOT%\src\WebGame.Server\bin\Debug\net10.0-windows\config.ini"
if errorlevel 1 goto :fail

rem Verify the outputs the server reads at startup.
if not exist "%ANALYSIS%\decoded-config\tables\ItemConfig.json" (
    call "%MESSAGES%" ERR_DECODED
    goto :fail
)
if not exist "%MANIFEST%" (
    call "%MESSAGES%" ERR_MANIFEST_MISSING
    goto :fail
)

echo.
echo ============================================================
call "%MESSAGES%" DONE_IMPORT
echo ============================================================
call "%MESSAGES%" LABEL_CAPTURE
echo   %CAPTURE%
call "%MESSAGES%" LABEL_DECODED
echo   %ANALYSIS%\decoded-config
call "%MESSAGES%" LABEL_MANIFEST
echo   %MANIFEST%
echo.
call "%MESSAGES%" NEXT_SERVER
echo.
pause
exit /b 0

:update_config
rem Update one config.ini through the helper, keeping a .bak backup.
if defined RESOURCE_BASE_URL (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\tools\Set-ServerResources.ps1" -ConfigPath "%~1" -CaptureRoot "%CAPTURE%" -ConfigRoot "%ANALYSIS%\decoded-config" -ResourceIndexPath "%MANIFEST%" -ResourceBaseUrl "%RESOURCE_BASE_URL%"
) else (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\tools\Set-ServerResources.ps1" -ConfigPath "%~1" -CaptureRoot "%CAPTURE%" -ConfigRoot "%ANALYSIS%\decoded-config" -ResourceIndexPath "%MANIFEST%"
)
exit /b %errorlevel%

:fail
echo.
call "%MESSAGES%" FAIL_IMPORT
pause
exit /b 1

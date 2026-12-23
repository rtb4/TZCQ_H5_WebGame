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
set "SNAPSHOT=%ANALYSIS%\client-snapshot.json"
set "INVENTORY=%ANALYSIS%\decoded-config\inventory.json"
set "MESSAGES=%ROOT%\tools\Show-Message.cmd"
set "REPORT_MESSAGE_FILE=%ROOT%\tools\messages.zh.txt"
set "REPORT_STAGE_KEY=REPORT_STAGE_PREP"
set "REPORT_ADVICE_KEY=REPORT_ADVICE_PREP"
set "REPORT_WARNING_MANIFEST="
set "REPORT_WARNING_RESOURCE="
set "CLIENT_VERSION="
set "PROTOCOL_DIFFS=-1"
set "SNAPSHOT_FALLBACKS=0"
set "CONFIG_REFERENCE_ISSUES=-1"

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
    set "REPORT_STAGE_KEY=REPORT_STAGE_NODE"
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_NODE"
    goto :fail
)
node -e "const major=Number(process.versions.node.split('.')[0]); if(major<18){process.exit(1)}"
if errorlevel 1 (
    call "%MESSAGES%" ERR_NODE_VERSION
    set "REPORT_STAGE_KEY=REPORT_STAGE_NODE_VERSION"
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_NODE_VERSION"
    goto :fail
)

rem Check the .NET 10 SDK used to build the collector.
where dotnet >nul 2>nul
if errorlevel 1 (
    call "%MESSAGES%" ERR_DOTNET
    set "REPORT_STAGE_KEY=REPORT_STAGE_DOTNET"
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_DOTNET"
    goto :fail
)
dotnet --list-sdks | findstr /R /C:"^10\." >nul
if errorlevel 1 (
    call "%MESSAGES%" ERR_DOTNET10
    set "REPORT_STAGE_KEY=REPORT_STAGE_DOTNET10"
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_DOTNET"
    goto :fail
)

rem PowerShell is used to update [Resources] without rewriting the whole file.
where powershell >nul 2>nul
if errorlevel 1 (
    call "%MESSAGES%" ERR_POWERSHELL
    set "REPORT_STAGE_KEY=REPORT_STAGE_POWERSHELL"
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_POWERSHELL"
    goto :fail
)

rem A capture session is required; extraction reads captures/objects and session logs.
if not exist "%CAPTURE%" (
    call "%MESSAGES%" ERR_CAPTURE
    echo   %CAPTURE%
    call "%MESSAGES%" HINT_CAPTURE_IMPORT
    set "REPORT_STAGE_KEY=REPORT_STAGE_CAPTURE"
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_CAPTURE"
    goto :fail
)
dir /b /ad "%CAPTURE%\session-*" >nul 2>nul
if errorlevel 1 (
    call "%MESSAGES%" ERR_SESSION
    call "%MESSAGES%" HINT_SESSION_IMPORT
    set "REPORT_STAGE_KEY=REPORT_STAGE_SESSION"
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_SESSION"
    goto :fail
)

rem Identify the complete client snapshot; protocol differences are diagnostic only.
set "REPORT_STAGE_KEY=REPORT_STAGE_SNAPSHOT"
call "%MESSAGES%" STEP_SNAPSHOT
node "%ANALYSIS%\build-client-snapshot.mjs"
if errorlevel 1 (
    call "%MESSAGES%" ERR_SNAPSHOT
    call "%MESSAGES%" HINT_SNAPSHOT
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_SNAPSHOT"
    goto :fail
)

call "%MESSAGES%" STEP_BUILD_IMPORT
set "REPORT_STAGE_KEY=REPORT_STAGE_BUILD"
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
set "REPORT_STAGE_KEY=REPORT_STAGE_MANIFEST"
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
set "REPORT_WARNING_MANIFEST=1"
goto :manifest_ready

:manifest_missing
call "%MESSAGES%" ERR_MANIFEST_NONE
call "%MESSAGES%" HINT_MANIFEST_MANUAL
call "%MESSAGES%" LABEL_LOG
echo   %MANIFEST_LOG%
set "REPORT_ADVICE_KEY=REPORT_ADVICE_MANIFEST"
goto :fail

:manifest_ready
set "REPORT_STAGE_KEY=REPORT_STAGE_MANIFEST_CHECK"
for %%A in ("%MANIFEST%") do set "MANIFEST_SIZE=%%~zA"
if not defined MANIFEST_SIZE goto :manifest_missing
if "%MANIFEST_SIZE%"=="0" goto :manifest_missing
call "%MESSAGES%" MANIFEST_READY
call "%MESSAGES%" LABEL_SIZE
echo   %MANIFEST_SIZE%

call "%MESSAGES%" STEP_EXTRACT_IMPORT
set "REPORT_STAGE_KEY=REPORT_STAGE_EXTRACT"
node "%ANALYSIS%\extract-configs.mjs"
if errorlevel 1 (
    call "%MESSAGES%" ERR_EXTRACT
    call "%MESSAGES%" HINT_EXTRACT
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_EXTRACT"
    goto :fail
)

rem Generate the local missing-item list from decoded compose tables; failure only degrades filtering.
call "%MESSAGES%" STEP_MISSING_ITEMS
node "%ANALYSIS%\build-item-missing-config.mjs"
if errorlevel 1 (
    call "%MESSAGES%" WARN_MISSING_ITEMS
) else (
    call "%MESSAGES%" MISSING_ITEMS_OK
)

rem Detect the resource origin from the capture index; failures keep the current config.
set "RESOURCE_BASE_URL="
for /f "usebackq delims=" %%U in (`powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\tools\Get-ResourceBaseUrl.ps1" -CacheIndex "%CAPTURE%\cache-index.jsonl" -Manifest "%MANIFEST%"`) do set "RESOURCE_BASE_URL=%%U"
if defined RESOURCE_BASE_URL (
    call "%MESSAGES%" LABEL_RESOURCE
    echo   %RESOURCE_BASE_URL%
) else (
    call "%MESSAGES%" WARN_RESOURCE
    set "REPORT_WARNING_RESOURCE=1"
)

call "%MESSAGES%" STEP_CONFIG_IMPORT
set "REPORT_STAGE_KEY=REPORT_STAGE_CONFIG"
call :update_config "%CONFIG%"
if errorlevel 1 (
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_CONFIG"
    goto :fail
)
rem Update existing build output configs as well, preserving their DB settings.
if exist "%ROOT%\src\WebGame.Server\bin\Release\net10.0-windows\config.ini" (
    set "REPORT_STAGE_KEY=REPORT_STAGE_RELEASE_CONFIG"
    call :update_config "%ROOT%\src\WebGame.Server\bin\Release\net10.0-windows\config.ini"
)
if errorlevel 1 (
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_RELEASE_CONFIG"
    goto :fail
)
if exist "%ROOT%\src\WebGame.Server\bin\Debug\net10.0-windows\config.ini" (
    set "REPORT_STAGE_KEY=REPORT_STAGE_DEBUG_CONFIG"
    call :update_config "%ROOT%\src\WebGame.Server\bin\Debug\net10.0-windows\config.ini"
)
if errorlevel 1 (
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_DEBUG_CONFIG"
    goto :fail
)

rem Verify the outputs the server reads at startup.
set "REPORT_STAGE_KEY=REPORT_STAGE_VERIFY"
if not exist "%ANALYSIS%\decoded-config\tables\ItemConfig.json" (
    call "%MESSAGES%" ERR_DECODED
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_DECODED"
    goto :fail
)
if not exist "%MANIFEST%" (
    call "%MESSAGES%" ERR_MANIFEST_MISSING
    set "REPORT_ADVICE_KEY=REPORT_ADVICE_MANIFEST_MISSING"
    goto :fail
)

echo.
echo ============================================================
call "%MESSAGES%" DONE_IMPORT
echo ============================================================
rem Read paths through the environment so apostrophes in a project path remain literal.
for /f "usebackq delims=" %%V in (`powershell -NoProfile -Command "(ConvertFrom-Json (Get-Content -Raw -Encoding UTF8 -LiteralPath $env:SNAPSHOT)).version"`) do set "CLIENT_VERSION=%%V"
for /f "usebackq delims=" %%D in (`powershell -NoProfile -Command "$s = ConvertFrom-Json (Get-Content -Raw -Encoding UTF8 -LiteralPath $env:SNAPSHOT); if ($s.protocolReport.status -eq 'compared') { [int]$s.protocolReport.differences } else { -1 }"`) do set "PROTOCOL_DIFFS=%%D"
for /f "usebackq delims=" %%F in (`powershell -NoProfile -Command "$s = ConvertFrom-Json (Get-Content -Raw -Encoding UTF8 -LiteralPath $env:SNAPSHOT); @($s.selectionWarnings).Count"`) do set "SNAPSHOT_FALLBACKS=%%F"
for /f "usebackq delims=" %%R in (`powershell -NoProfile -Command "$i = ConvertFrom-Json (Get-Content -Raw -Encoding UTF8 -LiteralPath $env:INVENTORY); if ($null -ne $i.missingReferences) { [int]$i.missingReferences } else { -1 }"`) do set "CONFIG_REFERENCE_ISSUES=%%R"
if not defined CLIENT_VERSION set "CLIENT_VERSION=unknown"
call :report_color Green REPORT_IMPORT_OK "%CLIENT_VERSION%"
if "%CONFIG_REFERENCE_ISSUES%"=="-1" (
    call :report_color Red REPORT_CONFIG_DIAG_UNAVAILABLE
) else if not "%CONFIG_REFERENCE_ISSUES%"=="0" (
    call :report_color Red REPORT_CONFIG_MISSING_REFERENCES "%CONFIG_REFERENCE_ISSUES%"
)
if "%PROTOCOL_DIFFS%"=="0" (
    call :report_color Green REPORT_PROTOCOL_OK
) else if "%PROTOCOL_DIFFS%"=="-1" (
    call :report_color Red REPORT_PROTOCOL_UNAVAILABLE
    call :report_color Red REPORT_PROTOCOL_UNAVAILABLE_ADVICE
) else (
    call :report_color Red REPORT_PROTOCOL_DIFFERENCES "%PROTOCOL_DIFFS%"
    call :report_color Red REPORT_PROTOCOL_DIFFERENCES_ADVICE
)
if not "%SNAPSHOT_FALLBACKS%"=="0" call :report_color Red REPORT_SNAPSHOT_FALLBACK "%CLIENT_VERSION%"
if defined REPORT_WARNING_MANIFEST call :report_color Red REPORT_MANIFEST_FALLBACK
if defined REPORT_WARNING_RESOURCE call :report_color Red REPORT_RESOURCE_FALLBACK
call "%MESSAGES%" LABEL_LOG
echo   %ANALYSIS%\protocol-diff.log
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
    powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\tools\Set-ServerResources.ps1" -ConfigPath "%~1" -CaptureRoot "%CAPTURE%" -ConfigRoot "%ANALYSIS%\decoded-config" -ResourceIndexPath "%MANIFEST%" -ResourceBaseUrl "%RESOURCE_BASE_URL%" -ClientSnapshotPath "%ANALYSIS%\client-snapshot.json"
) else (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%ROOT%\tools\Set-ServerResources.ps1" -ConfigPath "%~1" -CaptureRoot "%CAPTURE%" -ConfigRoot "%ANALYSIS%\decoded-config" -ResourceIndexPath "%MANIFEST%" -ClientSnapshotPath "%ANALYSIS%\client-snapshot.json"
)
exit /b %errorlevel%

:fail
echo.
call "%MESSAGES%" FAIL_IMPORT
call :report_color Red REPORT_IMPORT_FAILED
call :report_color Red %REPORT_STAGE_KEY%
call :report_color Red REPORT_ADVICE_TITLE
call :report_color Red %REPORT_ADVICE_KEY%
pause
exit /b 1

:report_color
rem Resolve localized text outside this ASCII-only script.
set "REPORT_COLOR=%~1"
set "REPORT_KEY=%~2"
set "REPORT_ARG0=%~3"
set "REPORT_ARG1=%~4"
powershell -NoProfile -Command "$line = [IO.File]::ReadAllLines($env:REPORT_MESSAGE_FILE, [Text.Encoding]::UTF8) | Where-Object { $_.StartsWith($env:REPORT_KEY + '=') } | Select-Object -First 1; if ($null -eq $line) { exit 1 }; $text = $line.Substring($env:REPORT_KEY.Length + 1); $text = $text.Replace('{0}', $env:REPORT_ARG0).Replace('{1}', $env:REPORT_ARG1); Write-Host $text -ForegroundColor $env:REPORT_COLOR"
if errorlevel 1 call "%MESSAGES%" %REPORT_KEY%
exit /b 0

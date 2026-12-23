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
set "TABLES=%ANALYSIS%\decoded-config\tables"
set "INVENTORY=%ANALYSIS%\decoded-config\inventory.json"
set "SNAPSHOT=%ANALYSIS%\client-snapshot.json"
set "SPAWNS=%ROOT%\src\WebGame.Server\Data\monster-spawns.json"
set "MESSAGES=%ROOT%\tools\Show-Message.cmd"
set "SNAPSHOT_VERSION="
set "DECODED_VERSION="

echo ============================================================
call "%MESSAGES%" BANNER_UPDATE
echo ============================================================
call "%MESSAGES%" LABEL_PROJECT
echo   %ROOT%
call "%MESSAGES%" LABEL_CAPTURE
echo   %CAPTURE%
call "%MESSAGES%" LABEL_SPAWNS
echo   %SPAWNS%
echo.

rem Check Node.js before running extraction scripts.
call "%ROOT%\tools\Find-Node.cmd"
if errorlevel 1 (
    call "%MESSAGES%" ERR_NODE
    call "%MESSAGES%" ERR_NODE_TRIED
    goto :fail
)
node -e "const major=Number(process.versions.node.split('.')[0]); if(major<18){process.exit(1)}"
if errorlevel 1 (
    call "%MESSAGES%" ERR_NODE_VERSION
    goto :fail
)
rem PowerShell reads the snapshot and decoded inventory before any table reuse.
where powershell >nul 2>nul
if errorlevel 1 (
    call "%MESSAGES%" ERR_POWERSHELL
    goto :fail
)

rem A capture session is required.
if not exist "%CAPTURE%" (
    call "%MESSAGES%" ERR_CAPTURE
    echo   %CAPTURE%
    call "%MESSAGES%" HINT_CAPTURE_IMPORT
    goto :fail
)
dir /b /ad "%CAPTURE%\session-*" >nul 2>nul
if errorlevel 1 (
    call "%MESSAGES%" ERR_SESSION
    call "%MESSAGES%" HINT_SESSION_TEST
    goto :fail
)

rem WebSocket frames are required to extract observed monster positions.
dir /b /s "%CAPTURE%\websocket.jsonl" >nul 2>nul
if errorlevel 1 (
    call "%MESSAGES%" ERR_WEBSOCKET
    call "%MESSAGES%" HINT_WEBSOCKET
    goto :fail
)

rem 审计与合并使用导入快照中的主包和地图对象，先按当前采集重新生成快照。
call "%MESSAGES%" STEP_SNAPSHOT_UPDATE
node "%ANALYSIS%\build-client-snapshot.mjs"
if errorlevel 1 (
    call "%MESSAGES%" ERR_SNAPSHOT
    call "%MESSAGES%" HINT_SNAPSHOT
    goto :fail
)

rem Existing config tables can only be reused when they came from this snapshot version.
for /f "usebackq delims=" %%V in (`powershell -NoProfile -Command "(ConvertFrom-Json (Get-Content -Raw -Encoding UTF8 -LiteralPath $env:SNAPSHOT)).version"`) do set "SNAPSHOT_VERSION=%%V"
if not defined SNAPSHOT_VERSION (
    call "%MESSAGES%" ERR_SNAPSHOT
    goto :fail
)
if exist "%INVENTORY%" for /f "usebackq delims=" %%V in (`powershell -NoProfile -Command "(ConvertFrom-Json (Get-Content -Raw -Encoding UTF8 -LiteralPath $env:INVENTORY)).clientVersion"`) do set "DECODED_VERSION=%%V"
if not exist "%TABLES%\MonstersConfig.json" set "DECODED_VERSION="
if not "%SNAPSHOT_VERSION%"=="%DECODED_VERSION%" (
    call "%MESSAGES%" STEP_UPDATE_EXTRACT
    node "%ANALYSIS%\extract-configs.mjs"
    if errorlevel 1 (
        call "%MESSAGES%" ERR_EXTRACT
        goto :fail
    )
) else (
    call "%MESSAGES%" STEP_UPDATE_CONFIG
)

call "%MESSAGES%" STEP_AUDIT
node "%ANALYSIS%\audit-monster-configs.mjs"
if errorlevel 1 (
    call "%MESSAGES%" ERR_AUDIT
    goto :fail
)

call "%MESSAGES%" STEP_OBSERVE
node "%ANALYSIS%\extract-monster-spawns.mjs"
if errorlevel 1 (
    call "%MESSAGES%" ERR_OBSERVE
    goto :fail
)

call "%MESSAGES%" STEP_MERGE
node "%ANALYSIS%\merge-monster-spawns.mjs" --preserve-existing
if errorlevel 1 (
    call "%MESSAGES%" ERR_MERGE
    goto :fail
)
if not exist "%SPAWNS%" (
    call "%MESSAGES%" ERR_SPAWNS_MISSING
    goto :fail
)

echo.
echo ============================================================
call "%MESSAGES%" DONE_UPDATE
echo ============================================================
call "%MESSAGES%" LABEL_SPAWNS
echo   %SPAWNS%
rem The merge script creates a backup when an existing file was updated.
if exist "%SPAWNS%.bak" (
    call "%MESSAGES%" LABEL_BACKUP
    echo   %SPAWNS%.bak
)
echo.
call "%MESSAGES%" NEXT_RESTART
echo.
pause
exit /b 0

:fail
echo.
call "%MESSAGES%" FAIL_UPDATE
pause
exit /b 1

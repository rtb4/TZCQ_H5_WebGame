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
set "SPAWNS=%ROOT%\src\WebGame.Server\Data\monster-spawns.json"
set "MESSAGES=%ROOT%\tools\Show-Message.cmd"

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
if errorlevel 1 goto :fail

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

rem Audit and merge use the fixed client main package and map data.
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
    goto :fail
)

rem Config tables are shared by the spawn audit; generate them only when missing.
if not exist "%TABLES%\MonstersConfig.json" (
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

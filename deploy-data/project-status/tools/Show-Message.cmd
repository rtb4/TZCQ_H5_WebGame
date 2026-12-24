@echo off
setlocal
rem Print a UTF-8 Chinese message by key from messages.zh.txt.
set "MESSAGES=%~dp0messages.zh.txt"
for /f "tokens=1,* delims==" %%A in ('findstr /b /l /c:"%~1=" "%MESSAGES%" 2^>nul') do (
    echo %%B
    goto :eof
)
echo [%~1]

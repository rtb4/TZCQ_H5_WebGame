@echo off
rem Locate node.exe and prepend its directory to PATH for the calling script.
rem This handles terminals that do not inherit the Trae SDK or nvm PATH.
set "NODE_EXE="
for /f "delims=" %%N in ('where node 2^>nul') do if not defined NODE_EXE set "NODE_EXE=%%N"

if not defined NODE_EXE if exist "%ProgramFiles%\nodejs\node.exe" set "NODE_EXE=%ProgramFiles%\nodejs\node.exe"
if not defined NODE_EXE if exist "%LOCALAPPDATA%\Programs\nodejs\node.exe" set "NODE_EXE=%LOCALAPPDATA%\Programs\nodejs\node.exe"
if not defined NODE_EXE if exist "%LOCALAPPDATA%\Volta\bin\node.exe" set "NODE_EXE=%LOCALAPPDATA%\Volta\bin\node.exe"
if not defined NODE_EXE if exist "%APPDATA%\nvm\node.exe" set "NODE_EXE=%APPDATA%\nvm\node.exe"
if not defined NODE_EXE if exist "%NVM_HOME%\node.exe" set "NODE_EXE=%NVM_HOME%\node.exe"
if not defined NODE_EXE if exist "%NVM_SYMLINK%\node.exe" set "NODE_EXE=%NVM_SYMLINK%\node.exe"
if not defined NODE_EXE if exist "%USERPROFILE%\scoop\apps\nodejs\current\node.exe" set "NODE_EXE=%USERPROFILE%\scoop\apps\nodejs\current\node.exe"
if not defined NODE_EXE if exist "%USERPROFILE%\.trae-cn\sdks\versions\node\current\node.exe" set "NODE_EXE=%USERPROFILE%\.trae-cn\sdks\versions\node\current\node.exe"

if not defined NODE_EXE exit /b 1
for %%D in ("%NODE_EXE%") do set "PATH=%%~dpD;%PATH%"
exit /b 0

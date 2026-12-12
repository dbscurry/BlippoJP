@echo off
setlocal DisableDelayedExpansion
set "OLDCP="
for /f "tokens=2 delims=:" %%i in ('chcp') do set "OLDCP=%%i"
chcp 65001 >nul
set "APP=%~dp0installer\Setup.exe"
if exist "%APP%" goto run
echo 導入用ファイルがありません。Releases の配布用ZIPをすべて展開してください。
echo BlippoJP-1.0.0-win-x64.zip
echo https://github.com/dbscurry/BlippoJP/releases
set "RC=1"
goto end

:run
set "GAME=%~f1"
if not defined GAME goto auto
if "%GAME:~-1%"=="\" set "GAME=%GAME:~0,-1%"
"%APP%" Install -GamePath "%GAME%"
set "RC=%ERRORLEVEL%"
goto end

:auto
"%APP%" Install
set "RC=%ERRORLEVEL%"

:end
pause
if defined OLDCP chcp %OLDCP% >nul
exit /b %RC%

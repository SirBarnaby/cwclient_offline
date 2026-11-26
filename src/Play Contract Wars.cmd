@echo off
setlocal
title Contract Wars (offline)
cd /d "%~dp0"

rem Contract Wars, played offline against the local CW.Server backend in CWServer\.
rem Starts the backend if it is not already running, waits until it listens on
rem 127.0.0.1:8099, runs the game, and closes the backend again when the game exits.
rem
rem The renderer is the one chosen in the game under Settings, CW KEX, Display
rem (BepInEx\config\com.cw.kex.cfg, "Renderer"). Direct3D 9 is the game's own and
rem the default; Direct3D 11 is started with the engine's -force-d3d11 switch.
rem A -force-d3d9 or -force-d3d11 given to this file wins over the setting.

set "STARTED=0"
call :listening
if errorlevel 1 (
    if not exist "%~dp0CWServer\CW.Server.exe" (
        echo CWServer\CW.Server.exe is missing.
        pause
        exit /b 1
    )
    start "Contract Wars local server" /min /d "%~dp0CWServer" "%~dp0CWServer\CW.Server.exe"
    set "STARTED=1"
)

set /a TRIES=0
:wait
call :listening
if not errorlevel 1 goto ready
set /a TRIES+=1
if %TRIES% geq 30 goto fail
timeout /t 1 /nobreak >nul
goto wait

:ready
set "RENDERER="
if exist "%~dp0BepInEx\config\com.cw.kex.cfg" (
    findstr /r /i /c:"^Renderer *= *Direct3D11" "%~dp0BepInEx\config\com.cw.kex.cfg" >nul 2>&1 && set "RENDERER=-force-d3d11"
)
echo.%* | findstr /i /c:"-force-d3d" >nul 2>&1 && set "RENDERER="
start "" /wait "%~dp0CWClient.exe" %RENDERER% %*
if "%STARTED%"=="1" taskkill /im CW.Server.exe /f >nul 2>&1
exit /b 0

:fail
echo.
echo The local Contract Wars server did not start within 30 seconds.
echo Open the minimized "Contract Wars local server" window, or run
echo CWServer\CW.Server.exe on its own, to see the error.
pause
exit /b 1

:listening
netstat -ano -p tcp | findstr /r /c:"127\.0\.0\.1:8099 .*LISTENING" /c:"0\.0\.0\.0:8099 .*LISTENING" >nul
exit /b %errorlevel%

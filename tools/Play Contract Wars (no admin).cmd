@echo off
setlocal
title Contract Wars (offline, no admin)
cd /d "%~dp0"

rem Starts Contract Wars without asking for admin rights.
rem The game unpacks its protection module (CW_Data_x86.dat) at the root of the
rem drive it runs from, and on C: that needs admin. This launcher gives the game
rem folder its own drive letter for this sign-in (subst, no admin needed) and
rem starts the game from there as a normal user, so the module lands in the game
rem folder instead. Nothing in the game is changed. The drive letter goes away
rem when the game closes; to remove it by hand, run: subst W: /d
rem Extra arguments go to the game, for example -kexhidden.

set "GAMEDIR=%~dp0"
if "%GAMEDIR:~-1%"=="\" set "GAMEDIR=%GAMEDIR:~0,-1%"
set "DRV="
set "MADE=0"
for %%L in (W V U T S R Q P O N M) do if not defined DRV if exist "%%L:\Play Contract Wars (no admin).cmd" if exist "%%L:\CW_Data_x86.dat" set "DRV=%%L:"
if not defined DRV for %%L in (W V U T S R Q P O N M) do if not defined DRV if not exist "%%L:\" (
    subst %%L: "%GAMEDIR%" && set "DRV=%%L:" && set "MADE=1"
)
if not defined DRV (
    echo No free drive letter was found for the game folder.
    pause
    exit /b 1
)

set "__COMPAT_LAYER=RunAsInvoker"
pushd "%DRV%\"
call "%DRV%\Play Contract Wars.cmd" %*
popd
if "%MADE%"=="1" subst %DRV% /d
exit /b 0

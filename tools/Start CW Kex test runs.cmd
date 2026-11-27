@echo off
rem Starts the CW Kex test runs on this PC (run-queue.ps1, next to this file).
rem
rem It opens one minimised window called "CW Kex test runs". While that window is
rem open it plays the game's self-test for each request waiting in
rem cw-build\queue, on a private desktop: no game window on screen, no sound
rem (-kexmute), mouse and keyboard stay yours. The one Direct3D 9 run cannot use a
rem private desktop: its window shows for a moment and is then kept off the left
rem edge of the screen.
rem
rem It never runs while the game is already open. To stop it, close its window.
rem It also starts with Windows from then on (a file "CW Kex test runs.cmd" in
rem the Startup folder; delete that file to undo).
start "CW Kex test runs" /min powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0run-queue.ps1"

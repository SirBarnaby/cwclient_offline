# hidden-run.ps1: one hidden CW Kex self-test run on a PC somebody is working at.
#
# What it does, in order:
#   1. Remembers the game's saved screen mode (HKCU\Software\Absolutsoft\Contract Wars, the three
#      "Screenmanager ..." values) and sets it to a 1280x720 window, so the game never starts fullscreen.
#   2. Creates BepInEx\config\kex-selftest.flag (the self-test removes it when it starts).
#   3. Starts the game detached through WMI with a hidden console, so it outlives this shell.
#      By default through the owner's "Play Contract Wars (no admin).cmd" (runs 2 and 3 of 26 Nov).
#      With -StartMinimised through a launcher written next to the logs instead: the same steps as
#      the owner's two launchers, but the game is started with "start /min" (run D of 26 Nov).
#      What that did in run D: BepInEx's log console stayed minimised, but the game window still
#      opened on screen for about 2.5 s before it minimised itself, and it held keyboard focus.
#   4. Watches every window of the game 10 times a second and writes what it sees to
#      <OutDir>\window-watch.log. A minimised game window gets its restore position set off the left
#      edge, so CW Kex restores it straight to there. Any game window found on a monitor is asked to
#      move off the left edge at once. If a game window has the keyboard, it is asked to minimise:
#      Windows then gives the keyboard to the window behind it and CW Kex restores the game window
#      without focus. (That hand-back was done by hand in run D and worked once the game was free
#      to act on it; in the watcher loop itself it has not run yet.) The watcher never activates,
#      raises or resizes anything.
#   5. Waits for the game to exit by itself (hard limit -MaxMinutes: asks it to close, then ends it).
#   6. Notes whether the three plugin settings files still match -CfgBefore (nothing is restored),
#      copies report.txt, the logs, the PNGs and the recordings the run made (the record stage's
#      mix, cue sheet, motion log and clips) to <OutDir>, and puts the saved screen mode back.
#
# With -Desktop <name> the game does not start on the desktop you are looking at. The script makes a
# second, private desktop in the same Windows session (CreateDesktop) and starts the launcher on it
# (CreateProcess with STARTUPINFO.lpDesktop; WMI does not apply a desktop on this PC),
# so every window of the game, of its server and of BepInEx's log console is created there: nothing
# appears on any monitor or in the taskbar, and nothing can take the keyboard or the mouse, because
# only the desktop in front receives input. The game still renders; the self-test reads its pictures
# back from the frame. The private desktop goes away when the script ends.
# -GameArgs adds arguments for the game itself, for example -force-d3d11.
#
# No game or BepInEx file is changed. No elevation. Run it as a background job:
#   powershell -File hidden-run.ps1 -OutDir C:\...\run10-logs\run-x -CfgBefore C:\...\cfg-before
param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string]$CfgBefore,          # folder with copies of com.cw.kex.cfg, com.cw.bots.cfg, com.cw.clientemu.cfg
    [int]$MaxMinutes = 15,
    [switch]$StartMinimised,     # start the game with "start /min" through hidden-launch.cmd (see 3)
    [switch]$NoWindowedPreset,   # leave the game's saved screen mode alone before the launch
    [string]$Desktop,            # name of a private desktop to run the game on (see above); empty = the usual desktop
    [string]$GameArgs,           # extra arguments for the game, e.g. "-force-d3d11"
    [switch]$Live                # the live split-screen test: the game stays on the screen, in front (see run-queue.ps1)
)

$game = 'C:\Users\barna\ReverseEngineering\cwclient'
$prefsKey = 'HKCU:\Software\Absolutsoft\Contract Wars'
$prefNames = @{
    Width      = 'Screenmanager Resolution Width_h182942802'
    Height     = 'Screenmanager Resolution Height_h2627697771'
    Fullscreen = 'Screenmanager Is Fullscreen mode_h3981298716'
}

New-Item -ItemType Directory -Force $OutDir | Out-Null
$log = Join-Path $OutDir 'window-watch.log'
$sw = [Diagnostics.Stopwatch]::StartNew()
function Note([string]$text) {
    $line = '{0} {1,7:F1}s  {2}' -f (Get-Date -Format 'HH:mm:ss'), ($sw.Elapsed.TotalSeconds), $text
    Add-Content -Path $log -Value $line -Encoding utf8
}

Add-Type @"
using System;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class WinWatch {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct WINDOWPLACEMENT { public int length, flags, showCmd; public POINT ptMin, ptMax; public RECT rcNormal; }
    public delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool GetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
    [DllImport("user32.dll")] static extern bool SetWindowPlacement(IntPtr h, ref WINDOWPLACEMENT p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] public static extern IntPtr CreateDesktopW(string name, IntPtr device, IntPtr devmode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll", SetLastError = true)] public static extern bool CloseDesktop(IntPtr desk);
    [DllImport("user32.dll")] static extern bool EnumDesktopWindows(IntPtr desk, EnumProc cb, IntPtr l);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct STARTUPINFO {
        public int cb; public string lpReserved, lpDesktop, lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }
    [StructLayout(LayoutKind.Sequential)] struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public uint dwProcessId, dwThreadId; }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateProcessW(string app, StringBuilder cmd, IntPtr pa, IntPtr ta, bool inherit, uint flags, IntPtr env, string dir, ref STARTUPINFO si, out PROCESS_INFORMATION pi);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

    // Starts a command line on a desktop ("WinSta0\name") with a hidden first window and a console of its
    // own, inheriting no handles. First outside the calling job (CREATE_BREAKAWAY_FROM_JOB); if Windows
    // refuses that, inside it. Returns the pid, or 0 with both error codes. WMI cannot do this: on this PC
    // Win32_ProcessStartup.WinstationDesktop is accepted and then not applied (measured 26 Nov).
    public static uint StartOnDesktop(string desktop, string commandLine, string workDir, out bool brokeAway, out int breakawayError, out int error) {
        const uint CREATE_NEW_CONSOLE = 0x10, CREATE_BREAKAWAY_FROM_JOB = 0x01000000;
        var si = new STARTUPINFO();
        si.cb = Marshal.SizeOf(typeof(STARTUPINFO));
        si.lpDesktop = desktop;
        si.dwFlags = 1;      // STARTF_USESHOWWINDOW
        si.wShowWindow = 0;  // SW_HIDE
        PROCESS_INFORMATION pi;
        brokeAway = true; breakawayError = 0; error = 0;
        if (!CreateProcessW(null, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, false, CREATE_NEW_CONSOLE | CREATE_BREAKAWAY_FROM_JOB, IntPtr.Zero, workDir, ref si, out pi)) {
            breakawayError = Marshal.GetLastWin32Error();
            brokeAway = false;
            if (!CreateProcessW(null, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, false, CREATE_NEW_CONSOLE, IntPtr.Zero, workDir, ref si, out pi)) {
                error = Marshal.GetLastWin32Error();
                return 0;
            }
        }
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
        return pi.dwProcessId;
    }

    // Every top-level window on a private desktop that belongs to one of the given processes.
    public static List<IntPtr> WindowsOnDesktop(IntPtr desk, uint[] pids) {
        var list = new List<IntPtr>();
        EnumProc cb = (h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (Array.IndexOf(pids, p) >= 0) list.Add(h); return true; };
        EnumDesktopWindows(desk, cb, IntPtr.Zero);
        GC.KeepAlive(cb);
        return list;
    }

    public static uint PidOf(IntPtr h) { uint p; GetWindowThreadProcessId(h, out p); return p; }
    public static string ClassOf(IntPtr h) { var sb = new StringBuilder(128); GetClassNameW(h, sb, sb.Capacity); return sb.ToString(); }

    // True when window a is drawn over window b (a comes first in the z-order).
    public static bool IsAbove(IntPtr a, IntPtr b) {
        if (a == b || b == IntPtr.Zero) return false;
        IntPtr h = a;
        for (int i = 0; i < 5000 && h != IntPtr.Zero; i++) { h = GetWindow(h, 2); if (h == b) return true; }
        return false;
    }

    // Every top-level window that belongs to one of the given processes.
    public static List<IntPtr> WindowsOf(uint[] pids) {
        var list = new List<IntPtr>();
        EnumProc cb = (h, l) => { uint p; GetWindowThreadProcessId(h, out p); if (Array.IndexOf(pids, p) >= 0) list.Add(h); return true; };
        EnumWindows(cb, IntPtr.Zero);
        GC.KeepAlive(cb);
        return list;
    }

    // What the last PlaceRestoreOffScreen did (null until it has finished).
    public static volatile string Placed;

    // For a minimised window: sets where it will sit once something restores it, without restoring or
    // activating it. On a worker thread, because the call waits until the window's own thread has time.
    public static void PlaceRestoreOffScreen(IntPtr h, int virtualLeft) {
        ThreadPool.QueueUserWorkItem(delegate {
            try {
                var p = new WINDOWPLACEMENT();
                p.length = Marshal.SizeOf(typeof(WINDOWPLACEMENT));
                if (!GetWindowPlacement(h, ref p)) { Placed = "could not read the window's placement"; return; }
                if (p.showCmd != 2) { Placed = "window was not minimised any more (show state " + p.showCmd + "), left alone"; return; }
                int w = p.rcNormal.R - p.rcNormal.L, hgt = p.rcNormal.B - p.rcNormal.T;
                string was = p.rcNormal.L + "," + p.rcNormal.T;
                int x = virtualLeft - w - 100;
                p.rcNormal.L = x; p.rcNormal.R = x + w;
                p.flags = 0;
                p.showCmd = 7; // SW_SHOWMINNOACTIVE: stays minimised, takes no focus
                bool ok = SetWindowPlacement(h, ref p);
                Placed = "restore position moved from " + was + " to " + x + "," + p.rcNormal.T + " (" + w + "x" + hgt + "), ok=" + ok;
            } catch (Exception e) { Placed = "failed: " + e.Message; }
        });
    }
}
"@

$SWP_NOSIZE = 0x1; $SWP_NOZORDER = 0x4; $SWP_NOACTIVATE = 0x10; $SWP_ASYNC = 0x4000
$GWL_STYLE = -16; $GWL_EXSTYLE = -20; $WS_POPUP = [int]0x80000000; $WS_EX_TOPMOST = 0x8
$vx = [WinWatch]::GetSystemMetrics(76); $vy = [WinWatch]::GetSystemMetrics(77)
$vw = [WinWatch]::GetSystemMetrics(78); $vh = [WinWatch]::GetSystemMetrics(79)

if (Get-Process CWClient -ErrorAction SilentlyContinue) { Note 'ABORT: CWClient.exe is already running'; return }
$serverWasRunning = [bool](Get-Process 'CW.Server' -ErrorAction SilentlyContinue)

# The launcher for -StartMinimised. It is the owner's two launchers in one file, kept out of the
# game folder, with "start /min" for the game.
$launcherText = @'
@echo off
setlocal
rem Written by hidden-run.ps1 for one hidden test run. Same steps as the owner's
rem "Play Contract Wars (no admin).cmd" and "Play Contract Wars.cmd": give the game folder a drive
rem letter (subst, no admin), start the local server if its port is not listening (8099 unless Windows
rem has reserved it: CWServer\choose-port.ps1 then moves it to a free one), run the game as a
rem normal user, end the server and remove the drive letter afterwards. One difference: the game is
rem started minimised, so its first window and BepInEx's log console do not open on the screen.
set "GAMEDIR=__GAMEDIR__"
set "DRV="
set "MADE=0"
for %%L in (W V U T S R Q P O N M) do if not defined DRV if exist "%%L:\Play Contract Wars (no admin).cmd" if exist "%%L:\CW_Data_x86.dat" set "DRV=%%L:"
if not defined DRV for %%L in (W V U T S R Q P O N M) do if not defined DRV if not exist "%%L:\" (
    subst %%L: "%GAMEDIR%" && set "DRV=%%L:" && set "MADE=1"
)
if not defined DRV exit /b 1

set "__COMPAT_LAYER=RunAsInvoker"
pushd "%DRV%\"
set "PORT="
if exist "%DRV%\CWServer\choose-port.ps1" for /f "usebackq delims=" %%P in (`powershell -NoProfile -ExecutionPolicy Bypass -File "%DRV%\CWServer\choose-port.ps1" -Game "%DRV%\."`) do set "PORT=%%P"
if not defined PORT set "PORT=8099"
set "STARTED=0"
call :listening
if errorlevel 1 (
    start "Contract Wars local server" /min /d "%DRV%\CWServer" "%DRV%\CWServer\CW.Server.exe"
    set "STARTED=1"
)
set /a TRIES=0
:wait
call :listening
if not errorlevel 1 goto ready
set /a TRIES+=1
if %TRIES% geq 30 goto done
ping -n 2 127.0.0.1 >nul
goto wait

:ready
start "" /min /wait "%DRV%\CWClient.exe" %*

:done
if "%STARTED%"=="1" taskkill /im CW.Server.exe /f >nul 2>&1
popd
if "%MADE%"=="1" subst %DRV% /d
exit /b 0

:listening
netstat -ano -p tcp | findstr /r /c:"127\.0\.0\.1:%PORT% .*LISTENING" /c:"0\.0\.0\.0:%PORT% .*LISTENING" >nul
exit /b %errorlevel%
'@

# --- the game's saved screen mode: remember it, and start in a window so the launch never takes the display
$before = Get-ItemProperty $prefsKey
$saved = @{}
foreach ($k in $prefNames.Keys) { $saved[$k] = $before.($prefNames[$k]) }
Note ("virtual screen {0},{1} {2}x{3}; screen prefs before: {4}x{5} fullscreen={6}" -f $vx, $vy, $vw, $vh, $saved.Width, $saved.Height, $saved.Fullscreen)
($saved | ConvertTo-Json) | Set-Content (Join-Path $OutDir 'screen-prefs-before.json') -Encoding utf8

$onScreenMs = 0.0; $fgMs = 0.0; $moves = 0; $firstSeenAt = $null; $limitHit = $false
$deskHandle = [IntPtr]::Zero; $deskSaid = @{}
try {
    if (-not $NoWindowedPreset) {
        Set-ItemProperty $prefsKey -Name $prefNames.Fullscreen -Value 0 -Type DWord
        Set-ItemProperty $prefsKey -Name $prefNames.Width -Value 1280 -Type DWord
        Set-ItemProperty $prefsKey -Name $prefNames.Height -Value 720 -Type DWord
        Note 'screen prefs preset for this launch: 1280x720 window'
    }

    # --- flag + launch (detached through WMI, hidden console)
    $runStart = Get-Date
    [IO.File]::WriteAllBytes((Join-Path $game 'BepInEx\config\kex-selftest.flag'), [byte[]]@())
    if ($StartMinimised) {
        $launcher = Join-Path $OutDir 'hidden-launch.cmd'
        [IO.File]::WriteAllText($launcher, ($launcherText.Replace('__GAMEDIR__', $game) -replace "`r?`n", "`r`n"), [Text.Encoding]::ASCII)
        Note 'launching through hidden-launch.cmd (game started minimised)'
    }
    else {
        $launcher = Join-Path $game 'Play Contract Wars (no admin).cmd'
        Note "launching through the owner's launcher"
    }
    $startup = ([wmiclass]'Win32_ProcessStartup').CreateInstance()
    $startup.ShowWindow = 0
    if ($Desktop) {
        # GENERIC_ALL on a new desktop of this session's window station; the handle is kept until the end.
        $deskHandle = [WinWatch]::CreateDesktopW($Desktop, [IntPtr]::Zero, [IntPtr]::Zero, 0, [uint32]0x10000000, [IntPtr]::Zero)
        if ($deskHandle -eq [IntPtr]::Zero) { throw ('private desktop could not be made, error ' + [Runtime.InteropServices.Marshal]::GetLastWin32Error()) }
        Note ("private desktop WinSta0\{0} made; the game starts on it" -f $Desktop)
    }
    $extra = if ($GameArgs) { ' ' + $GameArgs } else { '' }
    $hiddenArg = if ($Live) { '' } else { ' -kexhidden' }
    $cmdLine = 'cmd.exe /c ""' + $launcher + '"' + $hiddenArg + $extra + ' < NUL"'
    Note ('command line: ' + $cmdLine)
    if ($Desktop) {
        # Not through WMI: it does not apply WinstationDesktop here, the game would open on the normal desktop.
        $brokeAway = $false; $breakawayError = 0; $startError = 0
        $launcherPid = [WinWatch]::StartOnDesktop('WinSta0\' + $Desktop, $cmdLine, $game, [ref]$brokeAway, [ref]$breakawayError, [ref]$startError)
        if (-not $launcherPid) { throw ("launch on the private desktop failed: CreateProcess error {0} with CREATE_BREAKAWAY_FROM_JOB, error {1} without" -f $breakawayError, $startError) }
        if ($brokeAway) { Note ("launched with CreateProcess on WinSta0\{0}, CREATE_BREAKAWAY_FROM_JOB accepted (not tied to the calling job): launcher pid {1}" -f $Desktop, $launcherPid) }
        else { Note ("launched with CreateProcess on WinSta0\{0}, inside the calling job (CREATE_BREAKAWAY_FROM_JOB refused, error {1}): launcher pid {2}" -f $Desktop, $breakawayError, $launcherPid) }
    }
    else {
        $res = ([wmiclass]'Win32_Process').Create($cmdLine, $game, $startup)
        Note ("launched: ReturnValue {0}, launcher pid {1}" -f $res.ReturnValue, $res.ProcessId)
        if ($res.ReturnValue -ne 0) { throw 'launch failed' }
    }
    $launchAt = $sw.Elapsed.TotalSeconds

    # --- watch
    $seenGame = $false; $gonePolls = 0; $nextPids = 0.0
    $gamePids = @(); $srvPids = @()
    $last = @{}                       # hwnd -> last state text
    $asked = @{}                      # hwnd -> when the watcher last asked it to move
    $placed = @{}                     # hwnd -> restore position already set
    $placeSaid = $false
    $lastPoll = $sw.Elapsed.TotalMilliseconds
    $fgWasGame = $false
    $lastHandBack = -10.0

    while ($true) {
        $now = $sw.Elapsed.TotalSeconds
        $dt = $sw.Elapsed.TotalMilliseconds - $lastPoll; $lastPoll = $sw.Elapsed.TotalMilliseconds

        # The process list is the costly part: every poll until the game is up, then once a second.
        if (-not $seenGame -or $now -ge $nextPids) {
            $nextPids = $now + 1.0
            $gamePids = @([Diagnostics.Process]::GetProcessesByName('CWClient') | ForEach-Object { [uint32]$_.Id })
            $srvPids = @([Diagnostics.Process]::GetProcessesByName('CW.Server') | ForEach-Object { [uint32]$_.Id })
            $srvPids += @([Diagnostics.Process]::GetProcessesByName('WerFault') | ForEach-Object { [uint32]$_.Id })
            if ($gamePids.Count -gt 0) {
                if (-not $seenGame) { $seenGame = $true; Note ("CWClient.exe up, pid " + ($gamePids -join ',')) }
                $gonePolls = 0
            }
            elseif ($seenGame) { $gonePolls++ }
        }

        # Focus: any window of the game, shown or not.
        $fg = [WinWatch]::GetForegroundWindow()
        $fgIsGame = ($fg -ne [IntPtr]::Zero) -and ($gamePids -contains [WinWatch]::PidOf($fg))
        $anyOnScreen = $false

        if ($gamePids.Count + $srvPids.Count -gt 0) {
            $wins = [WinWatch]::WindowsOf([uint32[]]($gamePids + $srvPids))
            foreach ($h in $wins) {
                if (-not [WinWatch]::IsWindowVisible($h)) { continue }
                $cls = [WinWatch]::ClassOf($h)
                $pidW = [WinWatch]::PidOf($h)
                $isGame = $gamePids -contains $pidW
                $r = New-Object WinWatch+RECT
                [void][WinWatch]::GetWindowRect($h, [ref]$r)
                $iconic = [WinWatch]::IsIconic($h)
                $style = [WinWatch]::GetWindowLong($h, $GWL_STYLE); $ex = [WinWatch]::GetWindowLong($h, $GWL_EXSTYLE)
                $popup = ($style -band $WS_POPUP) -ne 0; $topmost = ($ex -band $WS_EX_TOPMOST) -ne 0
                $w = $r.R - $r.L; $hgt = $r.B - $r.T
                $ix = [Math]::Max(0, [Math]::Min($r.R, $vx + $vw) - [Math]::Max($r.L, $vx))
                $iy = [Math]::Max(0, [Math]::Min($r.B, $vy + $vh) - [Math]::Max($r.T, $vy))
                $onScreen = (-not $iconic) -and ($ix * $iy -gt 0)
                $isFg = ($h -eq $fg)
                if ($isGame -and $onScreen) { $anyOnScreen = $true }
                $who = if ($isGame) { 'game' } else { 'server/other' }
                $over = if ($onScreen) { ' overTheActiveWindow=' + [WinWatch]::IsAbove($h, $fg) } else { '' }
                $state = "{0} {1} [{2}] rect {3},{4} {5}x{6} minimised={7} popup={8} topmost={9} onScreen={10} ({11}x{12} px) foreground={13}{14}" -f $who, $h, $cls, $r.L, $r.T, $w, $hgt, $iconic, $popup, $topmost, $onScreen, $ix, $iy, $isFg, $over
                if ($last[$h] -ne $state) { $last[$h] = $state; Note $state }

                # A minimised game window: set where it will land when CW Kex restores it.
                if ($isGame -and $iconic -and $cls -eq 'UnityWndClass' -and -not $placed[$h] -and -not $Live) {
                    $placed[$h] = $true
                    [WinWatch]::PlaceRestoreOffScreen($h, $vx)
                    Note 'WATCHER asked the minimised game window to keep its restore position off screen'
                }

                # Any window of the game (the Unity window, BepInEx's log console) that is on a monitor is
                # sent off the left edge at once. The request is posted, so a busy game cannot stall the watch;
                # it is 100 px short of where CW Kex parks its windows, so CW Kex's own move still shows in its log.
                if ($isGame -and $onScreen -and -not $Live -and ($null -eq $asked[$h] -or ($now - $asked[$h]) -gt 0.5)) {
                    if ($null -eq $firstSeenAt) { $firstSeenAt = $now }
                    $asked[$h] = $now
                    $x = $vx - $w - 100
                    $ok = [WinWatch]::SetWindowPos($h, [IntPtr]::Zero, $x, $r.T, 0, 0, ($SWP_NOSIZE -bor $SWP_NOZORDER -bor $SWP_NOACTIVATE -bor $SWP_ASYNC))
                    $moves++
                    Note ("WATCHER asked [{0}] to move off screen to {1},{2} (posted={3})" -f $cls, $x, $r.T, $ok)
                }
            }
        }
        if (-not $placeSaid -and $null -ne [WinWatch]::Placed) { $placeSaid = $true; Note ('WATCHER ' + [WinWatch]::Placed) }

        # On a private desktop: note each window of the game once, as proof of where it lives.
        if ($deskHandle -ne [IntPtr]::Zero -and $gamePids.Count -gt 0) {
            foreach ($h in [WinWatch]::WindowsOnDesktop($deskHandle, [uint32[]]$gamePids)) {
                if ($deskSaid[$h]) { continue }
                $deskSaid[$h] = $true
                $r = New-Object WinWatch+RECT
                [void][WinWatch]::GetWindowRect($h, [ref]$r)
                Note ("on the private desktop: game window {0} [{1}] {2}x{3}" -f $h, [WinWatch]::ClassOf($h), ($r.R - $r.L), ($r.B - $r.T))
            }
        }

        if ($anyOnScreen) { $onScreenMs += $dt }
        if ($fgIsGame) { $fgMs += $dt }
        if ($fgIsGame -ne $fgWasGame) {
            $fgWasGame = $fgIsGame
            Note ("foreground window is now " + $(if ($fgIsGame) { 'THE GAME (' + [WinWatch]::ClassOf($fg) + ', shown=' + [WinWatch]::IsWindowVisible($fg) + ')' } else { 'not the game' }))
        }
        # A game window has the keyboard: ask it to minimise, once a second until it lets go. Windows then
        # gives the keyboard to the window behind it, and CW Kex restores the game window without focus.
        if ($fgIsGame -and -not $Live -and ($now - $lastHandBack) -gt 1.0) {
            $lastHandBack = $now
            $ok = [WinWatch]::ShowWindowAsync($fg, 6)
            Note ("WATCHER asked the game window that has the keyboard to minimise (posted={0})" -f $ok)
        }

        if ($seenGame -and $gonePolls -ge 3) { Note 'CWClient.exe has exited'; break }
        if (-not $seenGame -and ($now - $launchAt) -gt 120) { Note 'CWClient.exe never started within 120 s'; break }
        if (($now - $launchAt) -gt ($MaxMinutes * 60)) {
            $limitHit = $true
            Note "HARD LIMIT of $MaxMinutes min reached: asking the game to close"
            $toClose = if ($deskHandle -ne [IntPtr]::Zero) { [WinWatch]::WindowsOnDesktop($deskHandle, [uint32[]]$gamePids) } else { [WinWatch]::WindowsOf([uint32[]]$gamePids) }
            foreach ($h in $toClose) { if ([WinWatch]::ClassOf($h) -eq 'UnityWndClass') { [void][WinWatch]::PostMessage($h, 0x10, [IntPtr]::Zero, [IntPtr]::Zero) } }
            Start-Sleep -Seconds 20
            $left = @([Diagnostics.Process]::GetProcessesByName('CWClient'))
            if ($left.Count -gt 0) { Note 'still running after WM_CLOSE: ending CWClient.exe'; $left | ForEach-Object { try { $_.Kill() } catch { Note ("kill failed: " + $_.Exception.Message) } } }
            break
        }

        Start-Sleep -Milliseconds 100
    }
}
catch {
    Note ("WATCHER ERROR: " + $_.Exception.Message + " @ " + $_.InvocationInfo.ScriptLineNumber)
}
finally {
    Start-Sleep -Seconds 2

    # --- the plugin settings files as the game left them, before anything is copied back
    if ($CfgBefore) {
        foreach ($f in 'com.cw.kex.cfg', 'com.cw.bots.cfg', 'com.cw.clientemu.cfg') {
            $nowFile = Join-Path $game ('BepInEx\config\' + $f); $was = Join-Path $CfgBefore $f
            if ((Test-Path $nowFile) -and (Test-Path $was)) {
                $same = (Get-FileHash $nowFile -Algorithm SHA256).Hash -eq (Get-FileHash $was -Algorithm SHA256).Hash
                Note ("after exit, {0} byte-identical to the copy from before the run: {1}" -f $f, $same)
                if (-not $same) { Copy-Item $nowFile (Join-Path $OutDir ($f + '.after-run')) -Force }
            }
            else { Note ("after exit, {0}: a file to compare is missing" -f $f) }
        }
    }

    # --- keep this run's files at once (another launch would reset the log)
    foreach ($f in 'BepInEx\LogOutput.log', 'BepInEx\cw_bots_report.txt', 'BepInEx\kex-selftest\report.txt') {
        $src = Join-Path $game $f
        if (Test-Path $src) { Copy-Item $src $OutDir -Force }
    }
    Get-ChildItem (Join-Path $game 'BepInEx\kex-selftest') -Filter *.png -ErrorAction SilentlyContinue | Copy-Item -Destination $OutDir -Force
    # The recordings this run made; older ones (a clip is tens of megabytes) stay where they are.
    Get-ChildItem (Join-Path $game 'BepInEx\kex-selftest') -File -ErrorAction SilentlyContinue |
        Where-Object { $_.LastWriteTime -ge $runStart -and $_.Extension -in '.wav', '.csv', '.rgb', '.txt' -and $_.Name -ne 'report.txt' } |
        Copy-Item -Destination $OutDir -Force
    $out = Join-Path $game 'CWClient_Data\output_log.txt'
    if (Test-Path $out) { Copy-Item $out $OutDir -Force }

    # --- put the game's saved screen mode back (only once the game is gone: it writes it on exit)
    if (-not (Get-Process CWClient -ErrorAction SilentlyContinue)) {
        $after = Get-ItemProperty $prefsKey
        Note ("screen prefs left by the run: {0}x{1} fullscreen={2}" -f $after.($prefNames.Width), $after.($prefNames.Height), $after.($prefNames.Fullscreen))
        foreach ($k in $prefNames.Keys) { Set-ItemProperty $prefsKey -Name $prefNames[$k] -Value $saved[$k] -Type DWord }
        $check = Get-ItemProperty $prefsKey
        Note ("screen prefs restored: {0}x{1} fullscreen={2}" -f $check.($prefNames.Width), $check.($prefNames.Height), $check.($prefNames.Fullscreen))
    }
    else { Note 'screen prefs NOT restored: CWClient.exe is still running' }

    # --- the self-test flag must never wait for the owner's own next launch
    $flag = Join-Path $game 'BepInEx\config\kex-selftest.flag'
    if (Test-Path $flag) { Remove-Item $flag -Force; Note 'the self-test flag was still there (the game never took it): removed' }

    # --- a private desktop: nothing may be left running where nobody can see it
    if ($deskHandle -ne [IntPtr]::Zero) {
        Start-Sleep -Seconds 3
        $names = if ($serverWasRunning) { @('CWClient') } else { @('CWClient', 'CW.Server') }
        foreach ($name in $names) {
            foreach ($p in @([Diagnostics.Process]::GetProcessesByName($name))) {
                Note ("still running after the run, ending it: {0} pid {1}" -f $name, $p.Id)
                try { $p.Kill() } catch { Note ("kill failed: " + $_.Exception.Message) }
            }
        }
        Note ("private desktop closed: " + [WinWatch]::CloseDesktop($deskHandle))
    }

    Note ("SUMMARY game window on a monitor for {0:F0} ms, a game window had focus for {1:F0} ms, watcher moves {2}, first seen on screen at {3:F1} s, limit hit {4}" -f $onScreenMs, $fgMs, $moves, $firstSeenAt, $limitHit)
    Note 'DONE'
}

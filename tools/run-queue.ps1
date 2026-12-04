# run-queue.ps1: runs queued CW Kex self-test runs on this PC, one after the other.
#
# Started by its owner with "Start CW Kex test runs.cmd". While its window is open it looks in
# <root>\queue for request files (<name>.run.txt) and runs each one through hidden-run.ps1, which
# plays the game's self-test on a private desktop: nothing appears on screen. Results land in
# <root>\run13-logs\<name>. Close the window, or put a file called stop.txt in the queue folder,
# to end it. It puts "CW Kex test runs.cmd" into the Startup folder of this Windows account, so it
# is there again after a restart and later test runs need nobody at the PC. To undo that, delete
# that file from the Startup folder (Win+R, shell:startup).
#
# When a newer run-queue.ps1 is put in its place, it starts that one in its own stead between two
# runs, so that a change to it needs nobody at the PC either.
#
# A request file holds up to three lines:
#   args=-force-d3d11 -kexmute        arguments for the game; only -force-d3d9, -force-d3d11 and
#                                     CW Kex's own -kex... test switches are accepted
#   visible=yes                       run on the normal desktop instead of the private one (needed
#                                     for Direct3D 9, which cannot start on a private desktop). The
#                                     window is kept off the left edge of the screen. Only together
#                                     with -force-d3d9. The owner allowed these whenever a test
#                                     needs one (27 November 2026).
#   live=yes                          the live split-screen test: the game plays on the normal desktop, in
#                                     sight, and its self-test works it with keys and clicks sent through
#                                     Windows. Only with -kexonly=couchlive and -kextestdevices, and only
#                                     after nobody has used the PC for two minutes (it waits until then).
#                                     The game itself stops and gives the PC back the moment a person
#                                     touches a key or the mouse. The owner asked for split screen to be
#                                     tested on this PC's own screen (4 December 2026).
#   cooldown=5                        wait this many minutes (0 to 30) with the game closed before the
#                                     run, so that a warm PC does not make a later run look slower
# Nothing else can be asked of it: no other program, no other folder.
param(
    [string]$Root = 'C:\Users\barna\ReverseEngineering\cw-build',
    [string]$Game = 'C:\Users\barna\ReverseEngineering\cwclient',
    [string]$Runner,                 # hidden-run.ps1; default <root>\run10\tools\hidden-run.ps1
    [int]$IdleHours = 0,             # end after this many hours without a request; 0 = never
    [switch]$NoAutoStart,            # do not put the starter into the Startup folder
    [int]$VisibleRuns = 50,          # how many "visible=yes" runs one start of this script accepts
    [int]$PollSeconds = 5
)

$queue = Join-Path $Root 'queue'
$done = Join-Path $queue 'done'
$logs = Join-Path $Root 'run13-logs'
$cfg = Join-Path $Root 'run12-logs\cfg-before'
if (-not $Runner) { $Runner = Join-Path $Root 'run10\tools\hidden-run.ps1' }
$flag = Join-Path $Game 'BepInEx\config\kex-selftest.flag'
New-Item -ItemType Directory -Force $queue, $done, $logs | Out-Null

$created = $false
$mutex = New-Object Threading.Mutex($true, 'CWKexRunQueue', [ref]$created)
if (-not $created) {
    Write-Host 'The CW Kex test runs are already started in another window.'
    Start-Sleep 6
    exit 0
}

function Say([string]$text) {
    $line = '{0}  {1}' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $text
    Write-Host $line
    Add-Content -Path (Join-Path $queue 'log.txt') -Value $line -Encoding utf8
    Set-Content -Path (Join-Path $queue 'status.txt') -Value $line -Encoding utf8
}

function GameRunning {
    return @(Get-Process -Name 'CWClient', 'CW.Server' -ErrorAction SilentlyContinue).Count -gt 0
}

if (-not $NoAutoStart) {
    $starter = Join-Path $PSScriptRoot 'Start CW Kex test runs.cmd'
    $auto = Join-Path ([Environment]::GetFolderPath('Startup')) 'CW Kex test runs.cmd'
    $want = "@echo off`r`nrem Starts the CW Kex test runner when you sign in. Delete this file to stop that.`r`ncall `"" + $starter + "`"`r`n"
    try {
        if ((Test-Path $starter) -and (-not (Test-Path $auto) -or [IO.File]::ReadAllText($auto) -ne $want)) {
            [IO.File]::WriteAllText($auto, $want, [Text.Encoding]::ASCII)
            Say ('starts with Windows from now on: ' + $auto)
        }
    }
    catch { Say ('could not set the start with Windows: ' + $_.Exception.Message) }
}

Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class CwQueueIdle {
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
    public static int Seconds() {
        var i = new LastInput { Size = 8 };
        if (!GetLastInputInfo(ref i)) return 0;
        return (int)(unchecked((uint)Environment.TickCount - i.Time) / 1000);
    }
}
'@
$idleSaid = $null
$visibleLeft = $VisibleRuns
$self = $MyInvocation.MyCommand.Path
$selfStamp = (Get-Item $self).LastWriteTimeUtc
$cooled = $null
$idleSince = Get-Date
$waitSaid = $null
Say 'started; waiting for requests (close this window to stop)'

while ($true) {
    if (Test-Path (Join-Path $queue 'stop.txt')) { Say 'stop.txt found; ended'; break }
    # A newer copy of this script takes over: only here, between two runs.
    $starter = Join-Path $PSScriptRoot 'Start CW Kex test runs.cmd'
    if ((Get-Item $self).LastWriteTimeUtc -ne $selfStamp -and (Test-Path $starter)) {
        Start-Sleep 3   # the copy may still be arriving
        $errors = $null
        [void][Management.Automation.Language.Parser]::ParseFile($self, [ref]$null, [ref]$errors)
        if ($errors -and $errors.Count -gt 0) {
            Say 'a newer run-queue.ps1 is there but does not read as a script; staying with this one'
            $selfStamp = (Get-Item $self).LastWriteTimeUtc
        }
        else {
            Say 'a newer run-queue.ps1 is there; it takes over'
            $mutex.ReleaseMutex(); $mutex.Dispose()
            Start-Process -FilePath $env:ComSpec -ArgumentList ('/c "' + $starter + '"') -WindowStyle Hidden
            exit 0
        }
    }
    $req = Get-ChildItem -Path $queue -Filter '*.run.txt' -File | Sort-Object Name | Select-Object -First 1
    if (-not $req) {
        if ($IdleHours -gt 0 -and ((Get-Date) - $idleSince).TotalHours -ge $IdleHours) { Say 'no request for a long time; ended'; break }
        Start-Sleep $PollSeconds
        continue
    }

    $name = $req.Name -replace '\.run\.txt$', ''
    $private = $true
    $gameArgs = ''
    $cooldown = 0
    $live = $false
    foreach ($l in @(Get-Content $req.FullName)) {
        if ($l -match '^\s*visible\s*=\s*yes\s*$') { $private = $false }
        if ($l -match '^\s*live\s*=\s*yes\s*$') { $private = $false; $live = $true }
        if ($l -match '^\s*cooldown\s*=\s*(\d{1,2})\s*$') { $cooldown = [Math]::Min(30, [int]$Matches[1]) }
        if ($l -match '^\s*args\s*=\s*(.*)$') { $gameArgs = $Matches[1].Trim() }
    }
    $ok = $name -cmatch '^[a-z0-9][a-z0-9-]{0,40}$'
    foreach ($t in @($gameArgs -split '\s+' | Where-Object { $_ })) {
        if ($t -cnotmatch '^-(force-d3d(9|11)|kex[a-z]+(=[a-z0-9]+)?)$') { $ok = $false }
    }
    if ($live) {
        if ($visibleLeft -lt 1 -or $gameArgs -notmatch '(^|\s)-kexonly=couchlive(\s|$)' -or $gameArgs -notmatch '(^|\s)-kextestdevices(\s|$)') { $ok = $false }
    }
    elseif (-not $private -and ($visibleLeft -lt 1 -or $gameArgs -notmatch '(^|\s)-force-d3d9(\s|$)')) { $ok = $false }
    if (-not $ok) {
        Say ('request ' + $req.Name + ' refused (not one of the allowed kinds)')
        Move-Item $req.FullName (Join-Path $done ($req.Name + '.refused')) -Force
        continue
    }

    # Never while the game is in use: by its owner or by another test.
    if (GameRunning) {
        if ($waitSaid -ne $name) { $waitSaid = $name; Say ('request ' + $name + ' waits: the game is running') }
        Start-Sleep 10
        continue
    }
    $waitSaid = $null
    # A live run takes the screen, the keyboard and the mouse: only when nobody is using the PC.
    if ($live) {
        $idle = [CwQueueIdle]::Seconds()
        if ($idle -lt 120) {
            if ($idleSaid -ne $name) { $idleSaid = $name; Say ('request ' + $name + ' waits until nobody has used the PC for two minutes') }
            Start-Sleep 15
            continue
        }
        $idleSaid = $null
    }
    if ($cooldown -gt 0 -and $cooled -ne $name) {
        $cooled = $name
        Say ('request ' + $name + ' waits ' + $cooldown + ' min for the PC to cool down')
        Start-Sleep ($cooldown * 60)
        continue   # looks again: the game may have been opened meanwhile
    }

    $out = Join-Path $logs $name
    # The self-test changes CW Kex settings while it plays and puts them back at its end. A copy from
    # before the run covers a game that ends early (a crash, the time limit).
    $settings = Join-Path $Game 'BepInEx\config\com.cw.kex.cfg'
    $settingsBefore = Join-Path $queue 'settings-before-run.cfg'
    if (Test-Path $settings) { Copy-Item $settings $settingsBefore -Force }
    $command = "& '" + $Runner + "' -OutDir '" + $out + "' -CfgBefore '" + $cfg + "'"
    if ($private) { $command += ' -Desktop kex' + ($name -replace '[^a-z0-9]', '') }
    else { $visibleLeft-- }
    if ($live) { $command += ' -Live -MaxMinutes 22' }
    if ($gameArgs) { $command += " -GameArgs '" + $gameArgs + "'" }
    Say ('running ' + $name + ': ' + $gameArgs + $(if ($live) { ' (live, on the screen)' } elseif ($private) { ' (private desktop)' } else { ' (normal desktop, window kept off screen)' }))
    try {
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -Command $command *> (Join-Path $queue ($name + '.out.txt'))
        $code = $LASTEXITCODE
    }
    catch { $code = 'error: ' + $_.Exception.Message }
    # The self-test takes its flag away when it starts. If the game never got that far, it must not stay.
    if (Test-Path $flag) { Remove-Item $flag -Force; Say 'the self-test flag was still there and has been removed' }
    $report = Join-Path $out 'report.txt'
    $whole = (Test-Path $report) -and [bool](Select-String -Path $report -Pattern '^done: ' -Quiet)
    if (-not $whole -and (Test-Path $settingsBefore) -and -not (GameRunning)) {
        Copy-Item $settingsBefore $settings -Force
        Say ('run ' + $name + ' ended early; CW Kex settings put back as they were before it')
    }
    Move-Item $req.FullName (Join-Path $done $req.Name) -Force
    Say ('finished ' + $name + ' (' + $code + ')')
    $idleSince = Get-Date
}
$mutex.ReleaseMutex()

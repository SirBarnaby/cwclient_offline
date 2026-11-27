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
# A request file holds up to two lines:
#   args=-force-d3d11 -kexmute        arguments for the game; only -force-d3d9, -force-d3d11 and
#                                     CW Kex's own -kex... test switches are accepted
#   visible=yes                       run on the normal desktop instead of the private one (needed
#                                     for Direct3D 9, which cannot start on a private desktop). The
#                                     window is kept off the left edge of the screen. Accepted once
#                                     per start of this script, and only together with -force-d3d9.
# Nothing else can be asked of it: no other program, no other folder.
param(
    [string]$Root = 'C:\Users\barna\ReverseEngineering\cw-build',
    [string]$Game = 'C:\Users\barna\ReverseEngineering\cwclient',
    [string]$Runner,                 # hidden-run.ps1; default <root>\run10\tools\hidden-run.ps1
    [int]$IdleHours = 0,             # end after this many hours without a request; 0 = never
    [switch]$NoAutoStart,            # do not put the starter into the Startup folder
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

$visibleLeft = 1
$idleSince = Get-Date
$waitSaid = $null
Say 'started; waiting for requests (close this window to stop)'

while ($true) {
    if (Test-Path (Join-Path $queue 'stop.txt')) { Say 'stop.txt found; ended'; break }
    $req = Get-ChildItem -Path $queue -Filter '*.run.txt' -File | Sort-Object Name | Select-Object -First 1
    if (-not $req) {
        if ($IdleHours -gt 0 -and ((Get-Date) - $idleSince).TotalHours -ge $IdleHours) { Say 'no request for a long time; ended'; break }
        Start-Sleep $PollSeconds
        continue
    }

    $name = $req.Name -replace '\.run\.txt$', ''
    $private = $true
    $gameArgs = ''
    foreach ($l in @(Get-Content $req.FullName)) {
        if ($l -match '^\s*visible\s*=\s*yes\s*$') { $private = $false }
        if ($l -match '^\s*args\s*=\s*(.*)$') { $gameArgs = $Matches[1].Trim() }
    }
    $ok = $name -cmatch '^[a-z0-9][a-z0-9-]{0,40}$'
    foreach ($t in @($gameArgs -split '\s+' | Where-Object { $_ })) {
        if ($t -cnotmatch '^-(force-d3d(9|11)|kex[a-z]+(=[a-z0-9]+)?)$') { $ok = $false }
    }
    if (-not $private -and ($visibleLeft -lt 1 -or $gameArgs -notmatch '(^|\s)-force-d3d9(\s|$)')) { $ok = $false }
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

    $out = Join-Path $logs $name
    $command = "& '" + $Runner + "' -OutDir '" + $out + "' -CfgBefore '" + $cfg + "'"
    if ($private) { $command += ' -Desktop kex' + ($name -replace '[^a-z0-9]', '') }
    else { $visibleLeft-- }
    if ($gameArgs) { $command += " -GameArgs '" + $gameArgs + "'" }
    Say ('running ' + $name + ': ' + $gameArgs + $(if ($private) { ' (private desktop)' } else { ' (normal desktop, window kept off screen)' }))
    try {
        & powershell.exe -NoProfile -ExecutionPolicy Bypass -Command $command *> (Join-Path $queue ($name + '.out.txt'))
        $code = $LASTEXITCODE
    }
    catch { $code = 'error: ' + $_.Exception.Message }
    # The self-test takes its flag away when it starts. If the game never got that far, it must not stay.
    if (Test-Path $flag) { Remove-Item $flag -Force; Say 'the self-test flag was still there and has been removed' }
    Move-Item $req.FullName (Join-Path $done $req.Name) -Force
    Say ('finished ' + $name + ' (' + $code + ')')
    $idleSince = Get-Date
}
$mutex.ReleaseMutex()

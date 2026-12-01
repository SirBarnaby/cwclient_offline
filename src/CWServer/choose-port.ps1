# Chooses the port the local Contract Wars server listens on. "Play Contract Wars.cmd" runs this
# before it starts the server and uses the port it prints.
#
# The server listens on the "Port" in CW.Server_Data\server.json (8099 out of the box), and the game
# reaches it through the "Host" in BepInEx\config\com.cw.clientemu.cfg. Windows sometimes reserves a
# block of ports for Hyper-V, WSL or Docker when it starts (they are listed by
# "netsh interface ipv4 show excludedportrange protocol=tcp"), and a server on a reserved port stops
# at once with "An attempt was made to access a socket in a way forbidden by its access permissions".
# When the port cannot be opened, this moves the server to the first port that can and points the
# game at it, so the two files always agree. Nothing changes while the port works.
param([Parameter(Mandatory = $true)][string]$Game)

$ErrorActionPreference = 'Stop'
$serverJson = Join-Path $Game 'CWServer\CW.Server_Data\server.json'
$emuCfg = Join-Path $Game 'BepInEx\config\com.cw.clientemu.cfg'
$portPattern = '("Port"\s*:\s*)(\d+)'
$hostPattern = '(?m)^(Host\s*=\s*127\.0\.0\.1:)(\d+)'
# Ports tried when the saved one is blocked, in order. 8100 belongs to the test server (CWServer-test).
$candidates = @(8099..8199) + @(18099..18199) + @(28099..28199) | Where-Object { $_ -ne 8100 }

function Test-Listening([int]$port) {
    $listeners = [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners()
    foreach ($l in $listeners) {
        if ($l.Port -eq $port -and ($l.Address.Equals([Net.IPAddress]::Loopback) -or $l.Address.Equals([Net.IPAddress]::Any))) { return $true }
    }
    return $false
}

function Test-Free([int]$port) {
    $listener = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, $port)
    try { $listener.Start(); return $true }
    catch { return $false }
    finally { $listener.Stop() }
}

function Set-Port([string]$path, [string]$pattern, [int]$port) {
    $text = [IO.File]::ReadAllText($path)
    $changed = ([regex]$pattern).Replace($text, '${1}' + $port, 1)
    if ($changed -ne $text) { [IO.File]::WriteAllText($path, $changed, (New-Object Text.UTF8Encoding($false))) }
}

$port = 8099
try {
    $match = [regex]::Match([IO.File]::ReadAllText($serverJson), $portPattern)
    if ($match.Success) { $port = [int]$match.Groups[2].Value }

    if (-not (Test-Listening $port) -and -not (Test-Free $port)) {
        $blocked = $port
        $port = $candidates | Where-Object { $_ -ne $blocked -and -not (Test-Listening $_) -and (Test-Free $_) } | Select-Object -First 1
        if (-not $port) {
            # Every candidate is reserved or busy: let Windows hand out a free one.
            $listener = New-Object Net.Sockets.TcpListener([Net.IPAddress]::Loopback, 0)
            $listener.Start(); $port = $listener.LocalEndpoint.Port; $listener.Stop()
        }
        Set-Port $serverJson $portPattern $port
        [Console]::Error.WriteLine("Port $blocked cannot be opened (Windows has reserved it, or another program holds it), so the local server uses port $port now.")
    }

    # Keep the game pointed at the server (only when it points at this computer).
    if (Test-Path $emuCfg) { Set-Port $emuCfg $hostPattern $port }
}
catch {
    [Console]::Error.WriteLine("Could not check the server port: " + $_.Exception.Message)
}
Write-Output $port

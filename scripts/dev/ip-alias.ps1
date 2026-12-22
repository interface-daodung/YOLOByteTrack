# Add (or remove) the 192.168.1.100 IP alias used by the fake Wi-Fi camera URL.
# Windows needs administrator rights to add a secondary IP address.
param(
    [switch]$Remove,
    [string]$IpAddress = '192.168.1.100',
    [int]$PrefixLength = 24
)

. "$PSScriptRoot\_common.ps1"

function Test-Admin {
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Start-Elevated {
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $PSCommandPath)
    if ($Remove) { $argList += '-Remove' }
    $argList += @('-IpAddress', $IpAddress, '-PrefixLength', $PrefixLength)
    Start-Process -FilePath 'powershell.exe' -Verb RunAs -ArgumentList $argList | Out-Null
}

$existing = Get-NetIPAddress -IPAddress $IpAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue

if ($Remove) {
    if (-not $existing) {
        Write-Note "IP alias $IpAddress is not present."
        return
    }
    if (-not (Test-Admin)) {
        Write-Warn 'Administrator rights are required to remove the alias. Opening an elevated window...'
        Start-Elevated
        return
    }
    Remove-NetIPAddress -IPAddress $IpAddress -Confirm:$false -ErrorAction Stop
    Write-Step "Removed IP alias $IpAddress"
    return
}

if ($existing) {
    Write-Step "IP alias $IpAddress is already configured on '$($existing.InterfaceAlias)'."
    return
}

if (-not (Test-Admin)) {
    Write-Warn 'Administrator rights are required to add the alias. Opening an elevated window...'
    Write-Note 'Accept the UAC prompt, then run: make up'
    Start-Elevated
    return
}

$route = Get-NetRoute -DestinationPrefix '0.0.0.0/0' -ErrorAction SilentlyContinue |
    Sort-Object RouteMetric | Select-Object -First 1

if (-not $route) {
    throw 'Could not determine the default network interface.'
}

$alias = Get-NetAdapter -InterfaceIndex $route.InterfaceIndex
Write-Step "Adding $IpAddress/$PrefixLength to '$($alias.Name)'"

New-NetIPAddress -IPAddress $IpAddress -PrefixLength $PrefixLength `
    -InterfaceIndex $route.InterfaceIndex -ErrorAction Stop | Out-Null

Start-Sleep -Milliseconds 500
$check = Get-NetIPAddress -IPAddress $IpAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue
if ($check) {
    Write-Step "Done. The fake camera URL rtsp://admin:123456@${IpAddress}:554/stream is now reachable."
    Write-Note 'Remove it later with: make ip-alias-remove'
} else {
    throw 'The alias was not applied.'
}

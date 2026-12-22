# Show what is running and print the live counters.
. "$PSScriptRoot\_common.ps1"

function Show-Proc([string]$Name) {
    $saved = Get-SavedPid $Name
    if ($null -eq $saved) {
        Write-Host ("  {0,-10} : not started" -f $Name)
        return
    }
    $proc = Get-Process -Id $saved -ErrorAction SilentlyContinue
    if ($null -eq $proc) {
        Write-Host ("  {0,-10} : dead (PID {1})" -f $Name, $saved) -ForegroundColor Yellow
    } else {
        Write-Host ("  {0,-10} : running (PID {1})" -f $Name, $saved) -ForegroundColor Green
    }
}

$dashboardUrl = Get-StateValue 'dashboardUrl'
$webPort = 8090
if ($dashboardUrl) {
    try { $webPort = ([Uri]$dashboardUrl).Port } catch { }
}

Write-Host ''
Write-Host '  Processes'
Show-Proc 'mediamtx'
Show-Proc 'ffmpeg'
Show-Proc 'app'

Write-Host ''
Write-Host '  Ports'
$rtsp = if (Test-TcpPort 554) { 'open' } else { 'closed' }
$web = if (Test-TcpPort $webPort) { 'open' } else { 'closed' }
Write-Host ("  RTSP 554      : {0}" -f $rtsp)
Write-Host ("  HTTP {0,-8} : {1}" -f $webPort, $web)

$urls = @(
    @{ Name = 'Public camera'; Value = (Get-StateValue 'publicRtspUrl') },
    @{ Name = 'App camera'; Value = (Get-StateValue 'rtspUrl') },
    @{ Name = 'Dashboard'; Value = $dashboardUrl }
)

Write-Host ''
Write-Host '  URLs'
foreach ($item in $urls) {
    if ($item.Value) { Write-Host ("  {0,-14} : {1}" -f $item.Name, $item.Value) }
}

if ($dashboardUrl) {
    $base = $dashboardUrl.TrimEnd('/')
    if (-not (Test-IsYoloDashboard $base)) {
        Write-Host ''
        Write-Warn "Port $webPort is answered by a different program (not this dashboard)."
        Write-Host ''
        return
    }

    try {
        $stats = Invoke-RestMethod -Uri "$base/api/stats" -TimeoutSec 4
        Write-Host ''
        Write-Host '  Live stats'
        Write-Host ("  Total counted : {0}" -f $stats.total)
        if ($stats.uptimeSeconds -gt 0) {
            $rate = [math]::Round($stats.total / $stats.uptimeSeconds, 2)
            Write-Host ("  Rate          : {0} products/second" -f $rate)
        }
        Write-Host ("  Active tracks : {0}" -f $stats.activeTracks)
        Write-Host ("  FPS           : {0}" -f $stats.fps)
        Write-Host ("  Detections    : {0}" -f $stats.detections)
        Write-Host ("  Source        : {0}" -f $stats.source)
        Write-Host ("  Connected     : {0}" -f $stats.connected)
        if ($stats.byClass) {
            foreach ($prop in $stats.byClass.PSObject.Properties) {
                Write-Host ("  {0,-13} : {1}" -f $prop.Name, $prop.Value)
            }
        }
    } catch {
        Write-Host ''
        Write-Warn "Dashboard did not answer at $base/api/stats"
    }
}

Write-Host ''


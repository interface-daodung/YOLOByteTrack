# Stop the app, the ffmpeg publisher and the MediaMTX server.
. "$PSScriptRoot\_common.ps1"

$stopped = $false

if (Stop-SavedProcess 'app') { Write-Step 'Stopped counting app'; $stopped = $true }
if (Stop-SavedProcess 'ffmpeg') { Write-Step 'Stopped ffmpeg publisher'; $stopped = $true }
if (Stop-SavedProcess 'mediamtx') { Write-Step 'Stopped MediaMTX'; $stopped = $true }
if (Stop-SavedProcess 'onl') { Write-Step 'Stopped public tunnel'; $stopped = $true }

# Clean up stragglers that lost their PID (e.g. after a crash).
$ffmpegs = Get-CimInstance Win32_Process -Filter "Name='ffmpeg.exe'" -ErrorAction SilentlyContinue |
    Where-Object { $_.CommandLine -match 'rtsp://127\.0\.0\.1:\d+/stream' }
foreach ($proc in $ffmpegs) {
    Stop-ProcessTree $proc.ProcessId
    Write-Step "Stopped stray ffmpeg publisher (PID $($proc.ProcessId))"
    $stopped = $true
}

$mediamtx = Get-CimInstance Win32_Process -Filter "Name='mediamtx.exe'" -ErrorAction SilentlyContinue
foreach ($proc in $mediamtx) {
    Stop-ProcessTree $proc.ProcessId
    Write-Step "Stopped stray MediaMTX (PID $($proc.ProcessId))"
    $stopped = $true
}

# App started outside the scripts (or after state.json was lost) would keep holding
# the dashboard port, so the next 'make up' would fail on "port already in use".
$apps = Stop-RepoProcesses 'YOLOByteTrack.App.exe'
if ($apps -gt 0) {
    Write-Step "Stopped $apps leftover counting app instance(s)"
    $stopped = $true
}

$apps = Get-CimInstance Win32_Process -Filter "Name='YOLOByteTrack.App.exe'" -ErrorAction SilentlyContinue
foreach ($proc in $apps) {
    Stop-ProcessTree $proc.ProcessId
    Write-Step "Stopped stray counting app (PID $($proc.ProcessId))"
    $stopped = $true
}

Remove-Item $StateFile -Force -ErrorAction SilentlyContinue

if ($stopped) {
    Write-Step 'All demo processes stopped.'
} else {
    Write-Note 'Nothing was running.'
}

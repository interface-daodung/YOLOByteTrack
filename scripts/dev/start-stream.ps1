# Start the fake Wi-Fi camera:
#   MediaMTX RTSP server on :554 with auth admin / 123456
#   ffmpeg loops data/paint_conveyor.mp4 (or -VideoPath) into rtsp://127.0.0.1:554/stream
param(
    [int]$RtspPort = 554,
    [string]$CameraIp = '192.168.1.100',
    [string]$VideoPath
)

. "$PSScriptRoot\_common.ps1"

Initialize-RunDirs

# Clean any previous stream
if (Stop-SavedProcess 'mediamtx') { Write-Note 'Stopped previous MediaMTX' }
if (Stop-SavedProcess 'ffmpeg') { Write-Note 'Stopped previous ffmpeg publisher' }
Start-Sleep -Milliseconds 400

& "$PSScriptRoot\get-mediamtx.ps1"

$mediamtxDir = Join-Path $Root 'tools\mediamtx'
$mediamtxExe = Join-Path $mediamtxDir 'mediamtx.exe'
$configPath = Join-Path $mediamtxDir 'mediamtx.yml'
if ($VideoPath) {
    if (-not [System.IO.Path]::IsPathRooted($VideoPath)) {
        $videoPath = Join-Path $Root $VideoPath
    } else {
        $videoPath = $VideoPath
    }
} else {
    $videoPath = Join-Path $Root 'data\paint_conveyor.mp4'
}

if (-not (Test-Path $videoPath)) {
    $paintRenderer = Join-Path $Root 'tools\paintline3d\render.mjs'
    $paintDeps = Join-Path $Root 'tools\paintline3d\node_modules'
    $node = Get-Command node -ErrorAction SilentlyContinue
    if ($node -and (Test-Path $paintRenderer) -and (Test-Path $paintDeps) -and ($videoPath -like '*paint_conveyor.mp4')) {
        Write-Step 'Paint-line video missing; rendering data/paint_conveyor.mp4 from the 3D scene'
        $oldEap = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            & $node.Source $paintRenderer 2>&1 | ForEach-Object { Write-Note ("  " + $_.ToString().Trim()) }
            $code = $LASTEXITCODE
        } finally {
            $ErrorActionPreference = $oldEap
        }
        if ($code -ne 0) { throw "Failed to render paint-line video (exit $code)." }
    }
}
if (-not (Test-Path $videoPath)) {
    throw "Missing test video: $videoPath (run: node tools/paintline3d/render.mjs)"
}

if (-not (Test-Path $configPath)) {
    throw "Missing MediaMTX config: $configPath"
}

if (Test-TcpPort $RtspPort) {
    throw "Port $RtspPort is already in use. Stop the other program (or run 'make down') and retry."
}

$ffmpeg = (Get-Command ffmpeg -ErrorAction SilentlyContinue).Source
if (-not $ffmpeg) {
    throw "ffmpeg not found in PATH. Install it (winget install Gyan.FFmpeg) and retry."
}

# ---- MediaMTX -------------------------------------------------------------
$mtxLog = Join-Path $LogDir 'mediamtx.log'
$mtxErr = Join-Path $LogDir 'mediamtx.err.log'
Write-Step "Starting MediaMTX on port $RtspPort"
$mtx = Start-Process -FilePath $mediamtxExe -WorkingDirectory $mediamtxDir -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput $mtxLog -RedirectStandardError $mtxErr
Set-StateValue 'mediamtxPid' $mtx.Id

$mtxReady = $false
for ($i = 0; $i -lt 20; $i++) {
    if (Test-TcpPort $RtspPort) { $mtxReady = $true; break }
    Start-Sleep -Milliseconds 300
}

if (-not $mtxReady) {
    $tail = Get-Content $mtxErr -Tail 12 -ErrorAction SilentlyContinue
    throw "MediaMTX did not open port $RtspPort. $tail"
}

# ---- ffmpeg publisher -----------------------------------------------------
$publicUrl = "rtsp://admin:123456@${CameraIp}:${RtspPort}/stream"
$localUrl = "rtsp://admin:123456@127.0.0.1:${RtspPort}/stream"

$ffLog = Join-Path $LogDir 'ffmpeg.log'
$ffErr = Join-Path $LogDir 'ffmpeg.err.log'

$publishUrl = "rtsp://127.0.0.1:${RtspPort}/stream"
$args = @(
    '-hide_banner', '-loglevel', 'warning',
    '-re',
    '-stream_loop', '-1',
    '-i', "`"$videoPath`"",
    '-an',
    '-c:v', 'libx264', '-preset', 'veryfast', '-tune', 'zerolatency',
    '-pix_fmt', 'yuv420p', '-g', '30', '-b:v', '1500k',
    '-f', 'rtsp', '-rtsp_transport', 'tcp',
    $publishUrl
)

Write-Step "Publishing $videoPath -> $publishUrl"
$pub = Start-Process -FilePath $ffmpeg -ArgumentList $args -WorkingDirectory $Root -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput $ffLog -RedirectStandardError $ffErr
Set-StateValue 'ffmpegPid' $pub.Id

# ---- wait until MediaMTX reports the published stream as online -----------
$ready = $false
for ($i = 0; $i -lt 40; $i++) {
    if ($pub.HasExited) { break }
    if ((Test-Path $mtxLog) -and
        (Select-String -Path $mtxLog -Pattern 'is publishing to path|stream is available and online' -Quiet -ErrorAction SilentlyContinue)) {
        $ready = $true
        break
    }
    Start-Sleep -Milliseconds 500
}

if (-not $ready) {
    $tail = Get-Content $ffErr -Tail 15 -ErrorAction SilentlyContinue
    $mtxTail = Get-Content $mtxLog -Tail 10 -ErrorAction SilentlyContinue
    throw "RTSP stream did not become ready.`nMediaMTX: $mtxTail`nffmpeg: $tail"
}

# ---- remember the public URL + chosen host --------------------------------
$hasAlias = $null -ne (Get-NetIPAddress -IPAddress $CameraIp -AddressFamily IPv4 -ErrorAction SilentlyContinue)
if ($hasAlias) {
    Set-StateValue 'rtspUrl' $publicUrl
} else {
    Set-StateValue 'rtspUrl' $localUrl
}

Set-StateValue 'publicRtspUrl' $publicUrl

if ($hasAlias) {
    Write-Step "Fake camera ready at $publicUrl"
} else {
    Write-Warn "IP $CameraIp is not configured on this machine yet."
    Write-Warn "The stream is available at $localUrl for now."
    Write-Warn "To use the exact camera URL, run 'make ip-alias' in an elevated terminal."
}

Write-Note "Logs: $mtxLog"
Write-Note "Auth: admin / 123456 (username/password in the RTSP URL)"

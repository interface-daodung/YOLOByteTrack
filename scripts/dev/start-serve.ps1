# Build (optional) and start the counting app + web dashboard against the fake RTSP camera.
param(
    [switch]$NoBuild,
    [string]$RtspUrl,
    [string]$DashboardUrl = 'http://127.0.0.1:8090/',
    [string]$Model,
    [double]$Confidence = 0.45
)

. "$PSScriptRoot\_common.ps1"

Initialize-RunDirs

if (Stop-SavedProcess 'app') {
    Write-Note 'Stopped previous app instance'
    Start-Sleep -Milliseconds 400
} else {
    $stale = Stop-RepoProcesses 'YOLOByteTrack.App.exe'
    if ($stale -gt 0) {
        Write-Note "Stopped $stale leftover app instance(s)"
        Start-Sleep -Milliseconds 400
    }
}

$projectDir = Join-Path $Root 'src\YOLOByteTrack.App'
$exePath = Join-Path $projectDir 'bin\Release\net8.0\YOLOByteTrack.App.exe'

if (-not $NoBuild) {
    Write-Step 'Building YOLOByteTrack.App (Release)'
    & dotnet build (Join-Path $projectDir 'YOLOByteTrack.App.csproj') -c Release -v quiet | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed' }
}

if (-not (Test-Path $exePath)) {
    throw "App executable not found: $exePath (run: make build)"
}

if (-not $RtspUrl) {
    $RtspUrl = Get-StateValue 'rtspUrl'
}
if (-not $RtspUrl) {
    $RtspUrl = 'rtsp://admin:123456@127.0.0.1:554/stream'
    Write-Warn "No stream state found; using $RtspUrl"
}

if (-not $Model) {
    $yoloSmoto = Join-Path $Root 'models\yoloSmoto.onnx'
    $yoloSmotoS416 = Join-Path $Root 'models\yoloSmotoS416.onnx'
    $yoloSmotoNano = Join-Path $Root 'models\yoloSmotoNano.onnx'
    $yolox = Join-Path $Root 'models\yolox_s.onnx'
    # Prefer the 11-class models trained on the paint-line scene when present.
    if (Test-Path $yoloSmoto) { $Model = $yoloSmoto }
    elseif (Test-Path $yoloSmotoS416) { $Model = $yoloSmotoS416 }
    elseif (Test-Path $yoloSmotoNano) { $Model = $yoloSmotoNano }
    else { $Model = $yolox }
}

if (-not (Test-Path $Model)) {
    # Pull the missing model on demand from Hugging Face (hf CLI), if configured.
    $modelName = Split-Path $Model -Leaf
    Write-Warn "ONNX model not found ($modelName). Trying to pull it from Hugging Face via hf CLI..."
    try {
        & "$PSScriptRoot\get-models.ps1" -Name $modelName
    } catch {
        Write-Warn $_.Exception.Message
    }
    if (-not (Test-Path $Model)) {
        $pick = Get-ChildItem (Join-Path $Root 'models') -Filter '*.onnx' -ErrorAction SilentlyContinue |
            Sort-Object @{ Expression = { if ($_.Name -like 'yoloSmoto*') { 0 } else { 1 } } }
        if ($pick) { $Model = $pick[0].FullName }
    }
    if (-not (Test-Path $Model)) {
        throw "ONNX model not found: $Model. Run 'make setup' (configures Hugging Face repo in scripts/models.json) or put the .onnx file into models/."
    }
}

$modelLeaf = Split-Path $Model -Leaf

if (-not $PSBoundParameters.ContainsKey('Confidence')) {
    if ($modelLeaf -ieq 'yolox_s.onnx') { $Confidence = 0.3 }
    # 0.3 đo được recall/precision tốt nhất trên data/paint_conveyor.mp4.
    elseif ($modelLeaf -like 'yoloSmoto*') { $Confidence = 0.3 }
}

# 11-class moto parts models: ensure class names match the paint-line model.
if ($modelLeaf -like 'yoloSmoto*') {
    $motoClassNames = @(
        'COVER_HANDLE_FRONT', 'OVER_HEAD_LIGHT', 'COVER_MASK', 'COVER_FRONT_SHIELD', 'FENDER_FRONT',
        'COVER_SIDE_UPR_LH', 'COVER_SIDE_UPR_RH', 'COVER_BODY_LH', 'COVER_BODY_RH', 'COVER_CENTER', 'COVER_TAIL_LIGHT'
    )
    for ($i = 0; $i -lt $motoClassNames.Count; $i++) {
        Set-Item -Path "env:Model__ClassNames__$i" -Value $motoClassNames[$i]
    }
}

$uri = [Uri]$DashboardUrl
$port = if ($uri.Port -gt 0) { $uri.Port } else { 80 }

if (Test-TcpPort $port) {
    $who = Get-ServerIdentity "http://127.0.0.1:$port/"
    if ($who -eq 'yolobyte-track') {
        throw "Port $port is already serving another YOLOByteTrack dashboard (is the demo already running? try 'make down')."
    }
    throw "Port $port is already in use by another program (e.g. llama.cpp server also defaults to 8080). Choose another port: make up DASHBOARD_URL=http://127.0.0.1:8090/"
}

$logPath = Join-Path $Root 'data\logs\counts.csv'
New-Item -ItemType Directory -Force -Path (Split-Path $logPath) | Out-Null

# Configuration overrides (the app reads these through AddEnvironmentVariables()).
$env:VideoSource__Type = 'RTSP'
$env:VideoSource__RtspUrl = $RtspUrl
$env:VideoSource__RtspReconnectDelayMs = '1000'
$env:Display__ShowWindow = 'false'
$env:Dashboard__Enabled = 'true'
$env:Dashboard__Url = $DashboardUrl
$env:Dashboard__PreviewWidth = '960'
$env:Dashboard__JpegQuality = '72'
$env:Model__OnnxPath = (Resolve-Path $Model).Path
$env:Model__ConfidenceThreshold = [string]::Format([Globalization.CultureInfo]::InvariantCulture, '{0}', $Confidence)
# Tắt lọc dáng dọc (0.8 cũ từ bài toán lon đứng sẽ xoá nhầm FENDER_FRONT và COVER_HANDLE_FRONT nằm ngang).
$env:Model__MinAspectRatio = '0'
$env:Model__MaxAreaRatio = '0.2'
# Dẹp box "ma" lồng trong lon / bao trùm cả cụm lon (NMS thường không bỏ được vì IoU thấp).
$env:Model__ContainmentSuppressionRatio = '0.85'
$env:Model__ContainmentMinGrowth = '1.5'
$env:Counter__LogCsvPath = $logPath

# Tự động suy ra chiều băng chuyền trên màn hình từ camera.json:
# Trong scene.js, rack chuyển động theo +X.
# - Cam đặt ở Z < 0 nhìn về (0, y, 0) => vật chạy PHẢI -> TRÁI (RightToLeft).
# - Cam đặt ở Z >= 0 nhìn về (0, y, 0) => vật chạy TRÁI -> PHẢI (LeftToRight).
$camCfgPath = Join-Path $Root 'tools\paintline3d\camera.json'
if (Test-Path $camCfgPath) {
    try {
        $camCfg = Get-Content $camCfgPath -Raw | ConvertFrom-Json
        if ($camCfg.pos -and $camCfg.pos.Count -ge 3) {
            $camZ = [double]$camCfg.pos[2]
            $env:Counter__Direction = if ($camZ -lt 0) { 'RightToLeft' } else { 'LeftToRight' }
            Write-Note "Direction (from camera.json z=$camZ): $($env:Counter__Direction)"
        }
    } catch {
        Write-Warn "Could not parse camera.json for Counter__Direction: $($_.Exception.Message)"
    }
}

$serveLog = Join-Path $LogDir 'app.log'
$serveErr = Join-Path $LogDir 'app.err.log'

Write-Step "Starting counting app"
Write-Note "Camera : $RtspUrl"
Write-Note "Model  : $(Split-Path $Model -Leaf)"
Write-Note "Dashboard: $DashboardUrl"

$app = Start-Process -FilePath $exePath -WorkingDirectory (Split-Path $exePath) -WindowStyle Hidden -PassThru `
    -RedirectStandardOutput $serveLog -RedirectStandardError $serveErr
Set-StateValue 'appPid' $app.Id

$healthUrl = "http://127.0.0.1:$port/healthz"
$ready = $false
$foreign = $false
$deadline = (Get-Date).AddSeconds(45)
while ((Get-Date) -lt $deadline) {
    if ($app.HasExited) { break }
    $identity = Get-ServerIdentity $healthUrl
    if ($identity -eq 'yolobyte-track') { $ready = $true; break }
    if ($identity -eq 'other') {
        # Một server khác đang chiếm cổng: tuyệt đối không coi là app của mình đã sẵn sàng.
        $foreign = $true
        break
    }
    Start-Sleep -Milliseconds 400
}

if (-not $ready) {
    if ($app -and -not $app.HasExited) { Stop-Process -Id $app.Id -Force -ErrorAction SilentlyContinue }
    $err = Get-Content $serveErr -Tail 20 -ErrorAction SilentlyContinue
    $out = Get-Content $serveLog -Tail 20 -ErrorAction SilentlyContinue
    if ($foreign) {
        throw "Port $port is answered by a different server (not YOLOByteTrack). The dashboard is NOT this app's UI.`nUse another port: make up DASHBOARD_URL=http://127.0.0.1:8090/"
    }
    throw "App did not start.`n$err`n$out"
}

$openUrl = $DashboardUrl
if ($openUrl -match '0\.0\.0\.0|\+') {
    $openUrl = "http://127.0.0.1:$port/"
}
Set-StateValue 'dashboardUrl' $openUrl

Write-Step "Dashboard ready: $openUrl"
Write-Note "Logs: $serveLog"

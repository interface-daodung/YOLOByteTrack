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
$exePath = Join-Path $projectDir 'bin\Debug\net8.0\YOLOByteTrack.App.exe'

if (-not $NoBuild) {
    Write-Step 'Building YOLOByteTrack.App'
    & dotnet build (Join-Path $projectDir 'YOLOByteTrack.App.csproj') -c Debug -v quiet | Out-Null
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
    $yoloxConveyor = Join-Path $Root 'models\yolox_conveyor.onnx'
    $yolox = Join-Path $Root 'models\yolox_s.onnx'
    $conveyor = Join-Path $Root 'models\conveyor.onnx'
    $fallback = Join-Path $Root 'models\best.onnx'
    if (Test-Path $yoloxConveyor) { $Model = $yoloxConveyor }
    elseif (Test-Path $yolox) { $Model = $yolox }
    elseif (Test-Path $conveyor) { $Model = $conveyor }
    else { $Model = $fallback }
}

if (-not (Test-Path $Model)) {
    # Pull the missing model on demand from Hugging Face (hf CLI), if configured.
    $modelName = Split-Path $Model -Leaf
    $siblings = @('yolox_conveyor.onnx', 'conveyor.onnx', 'conveyor_640.onnx', 'yolox_s.onnx', 'best.onnx')
    $wanted = @($modelName)
    if ($siblings -contains $modelName) {
        # start-serve picks the highest-priority available model, so fetch the preferred one(s).
        $wanted = @('yolox_conveyor.onnx')
    }
    Write-Warn "ONNX model not found ($modelName). Trying to pull it from Hugging Face via hf CLI..."
    try {
        & "$PSScriptRoot\get-models.ps1" -Name $wanted
    } catch {
        Write-Warn $_.Exception.Message
    }
    if (-not (Test-Path $Model)) {
        $pick = Get-ChildItem (Join-Path $Root 'models') -Filter '*.onnx' -ErrorAction SilentlyContinue |
            Sort-Object @{ Expression = { if ($_.Name -eq 'yolox_conveyor.onnx') { 0 } elseif ($_.Name -eq 'conveyor.onnx') { 1 } else { 2 } } }
        if ($pick) { $Model = $pick[0].FullName }
    }
    if (-not (Test-Path $Model)) {
        throw "ONNX model not found: $Model. Run 'make setup' (configures Hugging Face repo in scripts/models.json) or put the .onnx file into models/."
    }
}

# Riêng YOLOX-S COCO pretrained nhận lon yếu nên cần ngưỡng thấp hơn.
if (-not $PSBoundParameters.ContainsKey('Confidence') -and (Split-Path $Model -Leaf) -ieq 'yolox_s.onnx') {
    $Confidence = 0.3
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
$env:Model__MinAspectRatio = '0.8'
$env:Model__MaxAreaRatio = '0.2'
# Dẹp box "ma" lồng trong lon / bao trùm cả cụm lon (NMS thường không bỏ được vì IoU thấp).
$env:Model__ContainmentSuppressionRatio = '0.85'
$env:Model__ContainmentMinGrowth = '1.5'
$env:Counter__LogCsvPath = $logPath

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

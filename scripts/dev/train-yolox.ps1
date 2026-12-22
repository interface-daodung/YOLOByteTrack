# Fine-tune YOLOX-S (Apache 2.0) on data/dataset and export models/yolox_conveyor.onnx.
param(
    [int]$Epochs = 50,
    [int]$Batch = 16,
    [int]$Threads = 12,
    [switch]$SkipConvert,
    [switch]$SkipTrain,
    [switch]$ExportOnly
)

. "$PSScriptRoot\_common.ps1"

$python = Get-RepoPython
$yoloxRoot = Join-Path $Root 'tools\YOLOX'
$expFile = 'exps\example\custom\yolox_conveyor.py'
$pretrained = Join-Path $yoloxRoot 'pretrained\yolox_s.pth'
$outputDir = Join-Path $Root 'scripts\runs\yolox\yolox_conveyor'
$logFile = Join-Path $Root 'scripts\runs\yolox\train_console.log'
$outOnnx = Join-Path $Root 'models\yolox_conveyor.onnx'

if (-not (Test-Path $yoloxRoot)) { throw "Missing $yoloxRoot" }
if (-not (Test-Path $pretrained)) {
    throw "Missing pretrained weights: $pretrained (download: https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/yolox_s.pth)"
}

$env:PYTHONIOENCODING = 'utf-8'
$env:PYTHONUNBUFFERED = '1'
$env:YOLOX_NUM_THREADS = "$Threads"

if (-not $SkipConvert -and -not $ExportOnly) {
    Write-Step 'Converting data/dataset to YOLOX COCO format'
    Push-Location $Root
    try {
        & $python 'scripts\prepare_yolox_dataset.py'
        if ($LASTEXITCODE -ne 0) { throw "Dataset conversion failed (exit code $LASTEXITCODE)" }
    } finally { Pop-Location }
}

if (-not $SkipTrain -and -not $ExportOnly) {
    New-Item -ItemType Directory -Force (Split-Path $logFile) | Out-Null
    Write-Step "Training YOLOX-S: epochs=$Epochs batch=$Batch imgsz=416 threads=$Threads (CPU)"
    Write-Note "Live log: $logFile"
    Push-Location $yoloxRoot
    try {
        & $python -u 'tools\train.py' -f $expFile -d 0 -b $Batch -c 'pretrained\yolox_s.pth' `
            max_epoch $Epochs 2>&1 | Tee-Object -FilePath $logFile
        if ($LASTEXITCODE -ne 0) { throw "Training failed (exit code $LASTEXITCODE)" }
    } finally { Pop-Location }
}

$weights = Join-Path $outputDir 'best_ckpt.pth'
if (-not (Test-Path $weights)) { $weights = Join-Path $outputDir 'latest_ckpt.pth' }
if (-not (Test-Path $weights)) { throw "Weights not found in $outputDir" }

Write-Step 'Exporting ONNX (raw output, opset 17)'
Push-Location $yoloxRoot
try {
    & $python -u 'tools\export_onnx.py' -f $expFile -c $weights `
        --output-name $outOnnx --no-onnxsim -o 17
    if ($LASTEXITCODE -ne 0) { throw "ONNX export failed (exit code $LASTEXITCODE)" }
} finally { Pop-Location }

if (-not (Test-Path $outOnnx)) { throw "ONNX export did not create $outOnnx" }
$size = [math]::Round((Get-Item $outOnnx).Length / 1MB, 2)
Write-Step "Model ready: $outOnnx ($size MB)"
Write-Note 'Set Model:OnnxPath = models/yolox_conveyor.onnx and ClassNames = ["product"] in appsettings.json.'

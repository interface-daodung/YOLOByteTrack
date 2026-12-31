# Fine-tune YOLOX-Tiny (1 class: rounded_bottle) for 50 epochs and export models/yolox_tiny_bottle.onnx.
#
# Usage:
#   scripts/dev/train-yolox-bottle.ps1                         # convert + train (50 epochs) + export ONNX
#   scripts/dev/train-yolox-bottle.ps1 -Epochs 50 -Batch 8
#   scripts/dev/train-yolox-bottle.ps1 -ExportOnly             # re-export from best checkpoint
param(
    [int]$Epochs = 50,
    [int]$Batch = 8,
    [int]$Threads = 8,
    [string]$Source = 'data\bottle_dataset',
    [string]$Dataset = 'data\yolox_bottle_dataset',
    [string]$OutOnnx = 'models\yolox_tiny_bottle.onnx',
    [string]$ClassName = 'rounded_bottle',
    [switch]$SkipConvert,
    [switch]$SkipTrain,
    [switch]$ExportOnly
)

. "$PSScriptRoot\_common.ps1"

$python = Get-RepoPython
$yoloxRoot = Join-Path $Root 'tools\YOLOX'
$expFile = 'exps\example\custom\yolox_tiny_bottle.py'
$pretrained = Join-Path $yoloxRoot 'pretrained\yolox_tiny.pth'
$pretrainedUrl = 'https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/yolox_tiny.pth'
$outputDir = Join-Path $Root 'scripts\runs\yolox_bottle\yolox_tiny_bottle_50e'
$logFile = Join-Path $Root 'scripts\runs\yolox_bottle\train_console.log'
$outOnnxPath = if ([System.IO.Path]::IsPathRooted($OutOnnx)) { $OutOnnx } else { Join-Path $Root $OutOnnx }

if (-not (Test-Path $yoloxRoot)) { throw "Missing $yoloxRoot" }
if (-not (Test-Path $pretrained) -and -not $ExportOnly) {
    Write-Step "Downloading pretrained YOLOX-Tiny weights -> $pretrained"
    New-Item -ItemType Directory -Force (Split-Path $pretrained) | Out-Null
    Invoke-WebRequest -Uri $pretrainedUrl -OutFile $pretrained -UseBasicParsing
    if (-not (Test-Path $pretrained)) { throw "Failed to download $pretrainedUrl" }
}

$env:PYTHONIOENCODING = 'utf-8'
$env:PYTHONUNBUFFERED = '1'
$env:YOLOX_NUM_THREADS = "$Threads"

if (-not $SkipConvert -and -not $ExportOnly) {
    $sourcePath = if ([System.IO.Path]::IsPathRooted($Source)) { $Source } else { Join-Path $Root $Source }
    if (-not (Test-Path (Join-Path $sourcePath 'images\train'))) {
        throw "Dataset not found: $sourcePath. Run render_dataset.mjs + crop_real_bottle.py first."
    }
    Write-Step "Converting YOLO dataset to YOLOX COCO format (1 class: $ClassName)"
    Push-Location $Root
    try {
        & $python 'scripts\prepare_yolox_dataset.py' --source $Source --output $Dataset --class-name $ClassName
        if ($LASTEXITCODE -ne 0) { throw "Dataset conversion failed (exit code $LASTEXITCODE)" }
    } finally { Pop-Location }
}

if (-not $SkipTrain -and -not $ExportOnly) {
    New-Item -ItemType Directory -Force (Split-Path $logFile) | Out-Null
    Write-Step "Training YOLOX-Tiny (1 class: $ClassName): epochs=$Epochs batch=$Batch imgsz=416 threads=$Threads"
    Write-Note "Live log: $logFile"
    Push-Location $yoloxRoot
    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $python -u 'tools\train.py' -f $expFile -d 0 -b $Batch -c 'pretrained\yolox_tiny.pth' `
            max_epoch $Epochs 2>&1 | Tee-Object -FilePath $logFile
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $oldEap
        Pop-Location
    }
    if ($code -ne 0) { throw "Training failed (exit code $code)" }
}

$weights = Join-Path $outputDir 'best_ckpt.pth'
if (-not (Test-Path $weights)) { $weights = Join-Path $outputDir 'latest_ckpt.pth' }
if (-not (Test-Path $weights)) { $weights = Join-Path $outputDir 'last_epoch_ckpt.pth' }
if (-not (Test-Path $weights)) { throw "Weights not found in $outputDir" }

Write-Step "Exporting ONNX (raw output, opset 17) -> $outOnnxPath"
New-Item -ItemType Directory -Force (Split-Path $outOnnxPath) | Out-Null
Push-Location $yoloxRoot
try {
    & $python -u 'tools\export_onnx.py' -f $expFile -c $weights `
        --output-name $outOnnxPath --no-onnxsim -o 17
    if ($LASTEXITCODE -ne 0) { throw "ONNX export failed (exit code $LASTEXITCODE)" }
} finally { Pop-Location }

if (-not (Test-Path $outOnnxPath)) { throw "ONNX export did not create $outOnnxPath" }
$size = [math]::Round((Get-Item $outOnnxPath).Length / 1MB, 2)
Write-Step "Model ready: $outOnnxPath ($size MB)"

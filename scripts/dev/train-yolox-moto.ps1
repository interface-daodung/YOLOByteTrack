# Fine-tune YOLOX-S (11 motorcycle body parts) and export models/yoloSmoto.onnx.
#
# Dataset is generated automatically from the 11 3D part models (no manual boxes):
#   node tools/paintline3d/render_dataset.mjs --count 800
#
# Usage:
#   scripts/dev/train-yolox-moto.ps1                     # convert + train + export
#   scripts/dev/train-yolox-moto.ps1 -Epochs 20 -Batch 8
#   scripts/dev/train-yolox-moto.ps1 -ExportOnly         # re-export from best checkpoint
param(
    [int]$Epochs = 20,
    [int]$Batch = 8,
    [int]$Threads = 12,
    [string]$Source = 'data\moto_parts_dataset',
    [string]$Dataset = 'data\yolox_moto_dataset',
    [string]$OutOnnx = 'models\yoloSmoto.onnx',
    [string]$ClassNames = 'COVER_HANDLE_FRONT,OVER_HEAD_LIGHT,COVER_MASK,COVER_FRONT_SHIELD,FENDER_FRONT,COVER_SIDE_UPR_LH,COVER_SIDE_UPR_RH,COVER_BODY_LH,COVER_BODY_RH,COVER_CENTER,COVER_TAIL_LIGHT',
    [switch]$SkipConvert,
    [switch]$SkipTrain,
    [switch]$ExportOnly
)

. "$PSScriptRoot\_common.ps1"

$python = Get-RepoPython
$yoloxRoot = Join-Path $Root 'tools\YOLOX'
$expFile = 'exps\example\custom\yolox_moto.py'
$pretrained = Join-Path $yoloxRoot 'pretrained\yolox_s.pth'
$outputDir = Join-Path $Root 'scripts\runs\yolox\yolox_moto'
$logFile = Join-Path $Root 'scripts\runs\yolox\train_moto_console.log'
$outOnnxPath = if ([System.IO.Path]::IsPathRooted($OutOnnx)) { $OutOnnx } else { Join-Path $Root $OutOnnx }

if (-not (Test-Path $yoloxRoot)) { throw "Missing $yoloxRoot" }
if (-not (Test-Path $pretrained)) {
    throw "Missing pretrained weights: $pretrained (download: https://github.com/Megvii-BaseDetection/YOLOX/releases/download/0.1.1rc0/yolox_s.pth)"
}

$env:PYTHONIOENCODING = 'utf-8'
$env:PYTHONUNBUFFERED = '1'
$env:YOLOX_NUM_THREADS = "$Threads"

if (-not $SkipConvert -and -not $ExportOnly) {
    $sourcePath = if ([System.IO.Path]::IsPathRooted($Source)) { $Source } else { Join-Path $Root $Source }
    if (-not (Test-Path (Join-Path $sourcePath 'images\train'))) {
        throw "Dataset not found: $sourcePath. Run: node tools/paintline3d/render_dataset.mjs --count 800"
    }
    Write-Step 'Converting YOLO dataset to YOLOX COCO format (11 classes)'
    Push-Location $Root
    try {
        & $python 'scripts\prepare_yolox_dataset.py' --source $Source --output $Dataset --class-names $ClassNames
        if ($LASTEXITCODE -ne 0) { throw "Dataset conversion failed (exit code $LASTEXITCODE)" }
    } finally { Pop-Location }
}

if (-not $SkipTrain -and -not $ExportOnly) {
    New-Item -ItemType Directory -Force (Split-Path $logFile) | Out-Null
    Write-Step "Training YOLOX-S (11 classes): epochs=$Epochs batch=$Batch imgsz=640 threads=$Threads (CPU)"
    Write-Note "Live log: $logFile"
    Push-Location $yoloxRoot
    # YOLOX probes nvidia-smi on startup and prints to stderr on CPU machines;
    # with ErrorActionPreference=Stop that would abort the whole pipeline.
    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $python -u 'tools\train.py' -f $expFile -d 0 -b $Batch -c 'pretrained\yolox_s.pth' `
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
Write-Note 'Set Model:OnnxPath = models/yoloSmoto.onnx and the 11 ClassNames in appsettings.json.'

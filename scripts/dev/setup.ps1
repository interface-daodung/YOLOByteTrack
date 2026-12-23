# One-shot setup for YOLOByteTrack.
#
#   - checks the toolchain (.NET 8 SDK, Node.js, ffmpeg) and installs missing ones via winget
#   - creates scripts/.venv and installs huggingface_hub[cli] (the `hf` CLI)
#   - installs tools/paintline3d node modules (needed to render the 3D paint-line video and dataset)
#   - downloads MediaMTX into tools/mediamtx
#   - renders data/paint_conveyor.mp4 from the 3D scene if it is missing
#   - pulls ONNX models into models/ from Hugging Face using `hf download` (when configured)
#   - builds the .NET app (restores NuGet packages)
#
# Models are optional during setup: configure the HF repo in scripts/models.json
# ("hfRepo") or via $env:HF_REPO, then run `make models` / `make setup`.
param(
    [switch]$SkipToolchain,
    [switch]$SkipModels,
    [switch]$SkipVideo,
    [switch]$SkipBuild,
    [switch]$Training,
    [switch]$Force
)

. "$PSScriptRoot\_common.ps1"

$problems = New-Object System.Collections.Generic.List[string]
$warnings = New-Object System.Collections.Generic.List[string]

function Test-Tool([string]$Command) {
    return [bool](Get-Command $Command -ErrorAction SilentlyContinue)
}

function Update-SessionPath {
    $candidates = @(
        (Join-Path $env:ProgramFiles 'dotnet'),
        (Join-Path $env:ProgramFiles 'nodejs'),
        (Join-Path $env:LOCALAPPDATA 'Microsoft\WinGet\Links'),
        (Join-Path $env:USERPROFILE '.local\bin')
    )
    foreach ($dir in $candidates) {
        if ((Test-Path $dir) -and ($env:Path -notlike "*$dir*")) {
            $env:Path = "$dir;$env:Path"
        }
    }
}

function Install-Winget([string]$Id, [string]$Label) {
    if ($SkipToolchain) {
        Write-Warn "$Label is missing (skipped install because -SkipToolchain was given)"
        return $false
    }
    $winget = Get-Command winget -ErrorAction SilentlyContinue
    if (-not $winget) {
        Write-Warn "$Label is missing and winget is not available. Install it manually."
        return $false
    }
    Write-Step "Installing $Label via winget ($Id)"
    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & winget install --id $Id -e --source winget `
            --accept-package-agreements --accept-source-agreements --disable-interactivity 2>&1 |
            ForEach-Object { Write-Note ("  " + $_.ToString().Trim()) }
    } finally {
        $ErrorActionPreference = $oldEap
    }
    Update-SessionPath
    return $true
}

function Ensure-Tool([string]$Command, [string]$WingetId, [string]$Label) {
    Update-SessionPath
    if (Test-Tool $Command) {
        Write-Note "$Label found: $((Get-Command $Command).Source)"
        return $true
    }
    if (Install-Winget $WingetId $Label) {
        if (Test-Tool $Command) {
            Write-Note "$Label installed: $((Get-Command $Command).Source)"
            return $true
        }
        Write-Warn "$Label was installed but is not on PATH in this session - open a new terminal before using it."
        return $false
    }
    return $false
}

function Invoke-Checked([string]$Label, [scriptblock]$Action) {
    Write-Step $Label
    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $Action
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $oldEap
    }
    if ($null -ne $code -and $code -ne 0) { throw "$Label failed (exit code $code)" }
}

Write-Host ''
Write-Host '  YOLOByteTrack setup' -ForegroundColor Cyan
Write-Host '  -------------------' -ForegroundColor DarkCyan
Write-Host ''

# ---- 1. Toolchain -----------------------------------------------------------
Write-Step 'Checking toolchain'
$hasDotnet = Ensure-Tool 'dotnet' 'Microsoft.DotNet.SDK.8' '.NET 8 SDK'
$hasNode = Ensure-Tool 'node' 'OpenJS.NodeJS.LTS' 'Node.js'
$hasFfmpeg = Ensure-Tool 'ffmpeg' 'Gyan.FFmpeg' 'ffmpeg'
if (-not $hasDotnet) { $problems.Add('.NET 8 SDK not available (https://dotnet.microsoft.com/download/dotnet/8.0)') }
if (-not $hasNode) { $problems.Add('Node.js not available (https://nodejs.org)') }
if (-not $hasFfmpeg) { $problems.Add('ffmpeg not available (winget install Gyan.FFmpeg)') }

# ---- 2. Python venv + hf CLI ------------------------------------------------
Write-Step 'Preparing Python venv (scripts/.venv) and hf CLI'
$venvDir = Join-Path $Root 'scripts\.venv'
$venvPy = Join-Path $venvDir 'Scripts\python.exe'
$hfExe = Join-Path $venvDir 'Scripts\hf.exe'

function Test-VenvPython {
    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $venvPy -c 'import sys' *> $null
        return ($LASTEXITCODE -eq 0)
    } catch {
        return $false
    } finally {
        $ErrorActionPreference = $oldEap
    }
}

if ((Test-Path $venvPy) -and -not (Test-VenvPython)) {
    Write-Warn "Existing venv looks broken, recreating: $venvDir"
    Remove-Item $venvDir -Recurse -Force -ErrorAction SilentlyContinue
}

if (-not (Test-Path $venvPy)) {
    $created = $false
    $uv = Get-Command uv -ErrorAction SilentlyContinue
    if ($uv) {
        Write-Step "Creating venv with uv: $venvDir"
        $oldEap = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        & $uv.Source venv $venvDir
        $code = $LASTEXITCODE
        $ErrorActionPreference = $oldEap
        $created = ($code -eq 0) -and (Test-Path $venvPy)
    }
    if (-not $created) {
        $basePython = $null
        foreach ($candidate in @('python', 'python3')) {
            $cmd = Get-Command $candidate -ErrorAction SilentlyContinue
            if ($cmd -and $cmd.Source -notmatch 'WindowsApps') {
                $oldEap = $ErrorActionPreference
                $ErrorActionPreference = 'Continue'
                & $cmd.Source -c 'import sys; sys.exit(0 if sys.version_info[:2] >= (3, 10) else 1)' *> $null
                $ok = ($LASTEXITCODE -eq 0)
                $ErrorActionPreference = $oldEap
                if ($ok) { $basePython = $cmd.Source; break }
            }
        }
        if (-not $basePython -and (Test-Tool 'py')) {
            $basePython = 'py'
        }
        if (-not $basePython) {
            if (Install-Winget 'Python.Python.3.12' 'Python 3.12') {
                Update-SessionPath
                $py312 = Join-Path $env:LOCALAPPDATA 'Programs\Python\Python312\python.exe'
                if (Test-Path $py312) { $basePython = $py312 }
            }
        }
        if ($basePython) {
            Write-Step "Creating venv with $basePython : $venvDir"
            $venvArgs = @('-m', 'venv', $venvDir)
            if ($basePython -eq 'py') { $venvArgs = @('-3', '-m', 'venv', $venvDir) }
            Invoke-Checked 'python -m venv' { & $basePython @venvArgs }
            $created = Test-Path $venvPy
        }
    }
    if (-not $created) {
        $problems.Add('Could not create scripts/.venv (install Python 3.10+ or uv, then rerun make setup)')
    }
}

if ((Test-Path $venvPy) -and (Test-VenvPython)) {
    $oldEap = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        & $venvPy -m pip --version *> $null
        $hasPip = ($LASTEXITCODE -eq 0)
    } finally {
        $ErrorActionPreference = $oldEap
    }
    if (-not $hasPip) {
        Write-Step 'Bootstrapping pip in scripts/.venv'
        $oldEap = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            & $venvPy -m ensurepip --upgrade 2>&1 | ForEach-Object { Write-Note ("  " + $_.ToString().Trim()) }
            & $venvPy -m pip --version *> $null
            $hasPip = ($LASTEXITCODE -eq 0)
        } finally {
            $ErrorActionPreference = $oldEap
        }
    }

    $hfOk = $false
    if (Test-Path $hfExe) {
        $oldEap = $ErrorActionPreference
        $ErrorActionPreference = 'Continue'
        try {
            & $hfExe version *> $null
            $hfOk = ($LASTEXITCODE -eq 0)
        } finally {
            $ErrorActionPreference = $oldEap
        }
    }
    if (-not $hfOk) {
        if ($hasPip) {
            Write-Step 'Installing Hugging Face CLI (huggingface_hub) into scripts/.venv'
            $oldEap = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            try {
                & $venvPy -m pip install --upgrade 'huggingface_hub>=0.34' 2>&1 |
                    ForEach-Object { Write-Note ("  " + $_.ToString().Trim()) }
                $code = $LASTEXITCODE
            } finally {
                $ErrorActionPreference = $oldEap
            }
            if ($code -eq 0 -and (Test-Path $hfExe)) {
                $hfOk = $true
                Write-Note "hf CLI ready: $hfExe"
            } else {
                $warnings.Add('hf CLI could not be installed (check network access)')
            }
        } else {
            $warnings.Add('pip is not available in scripts/.venv; hf CLI was not installed')
        }
    } else {
        Write-Note "hf CLI already installed: $hfExe"
    }

    if ($Training) {
        $req = Join-Path $Root 'scripts\requirements.txt'
        if ($hasPip -and (Test-Path $req)) {
            Write-Step 'Installing Python training dependencies (scripts/requirements.txt)'
            $oldEap = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            try {
                & $venvPy -m pip install -r $req 2>&1 | ForEach-Object { Write-Note ("  " + $_.ToString().Trim()) }
                $code = $LASTEXITCODE
            } finally {
                $ErrorActionPreference = $oldEap
            }
            if ($code -ne 0) { $warnings.Add('Training dependencies failed to install (scripts/requirements.txt)') }
        }
    } else {
        Write-Note 'Skipping Python training deps (use: make setup ARGS="-Training")'
    }
}

# ---- 3. Node modules for the 3D renderer ------------------------------------
$paintlineDir = Join-Path $Root 'tools\paintline3d'
$nodeModules = Join-Path $paintlineDir 'node_modules'
if ($hasNode) {
    if ($Force -or -not (Test-Path $nodeModules)) {
        $npm = Get-Command 'npm.cmd' -ErrorAction SilentlyContinue
        if (-not $npm) { $npm = Get-Command 'npm' -ErrorAction SilentlyContinue }
        if ($npm) {
            Write-Step 'Installing tools/paintline3d dependencies (npm ci)'
            Push-Location $paintlineDir
            try {
                Invoke-Checked 'npm ci' { & $npm.Source ci --no-audit --no-fund }
            } finally {
                Pop-Location
            }
        } else {
            $warnings.Add('npm not found; tools/paintline3d dependencies were not installed')
        }
    } else {
        Write-Note "Node modules already present: $nodeModules"
    }
} else {
    $warnings.Add('Node.js missing; tools/paintline3d dependencies were not installed')
}

# ---- 4. MediaMTX ------------------------------------------------------------
if ($Force -or -not (Test-Path (Join-Path $Root 'tools\mediamtx\mediamtx.exe'))) {
    try {
        & "$PSScriptRoot\get-mediamtx.ps1" -Force:$Force
    } catch {
        $problems.Add("MediaMTX download failed: $($_.Exception.Message)")
    }
} else {
    Write-Note 'MediaMTX already present: tools\mediamtx\mediamtx.exe'
}

# ---- 5. Synthetic paint-line video ------------------------------------------
$videoPath = Join-Path $Root 'data\paint_conveyor.mp4'
if ($SkipVideo) {
    Write-Note 'Skipping demo video render (-SkipVideo)'
} elseif ($Force -or -not (Test-Path $videoPath)) {
    if ($hasNode -and (Test-Path $nodeModules) -and $hasFfmpeg) {
        Write-Step 'Rendering data/paint_conveyor.mp4 from the 3D scene'
        Push-Location $paintlineDir
        try {
            $oldEap = $ErrorActionPreference
            $ErrorActionPreference = 'Continue'
            try {
                & node 'render.mjs' 2>&1 | ForEach-Object { Write-Note ("  " + $_.ToString().Trim()) }
                $code = $LASTEXITCODE
            } finally {
                $ErrorActionPreference = $oldEap
            }
        } finally {
            Pop-Location
        }
        if ($code -ne 0 -or -not (Test-Path $videoPath)) {
            $problems.Add('Paint-line video render failed (run manually: node tools/paintline3d/render.mjs)')
        }
    } else {
        $warnings.Add('Paint-line video missing and renderer is not ready (need Node.js, node modules and ffmpeg)')
    }
} else {
    Write-Note "Paint-line video already present: $videoPath"
}

# ---- 6. ONNX models via hf CLI ----------------------------------------------
if ($SkipModels) {
    Write-Note 'Skipping model download (-SkipModels)'
} else {
    try {
        & "$PSScriptRoot\get-models.ps1" -Force:$Force
    } catch {
        Write-Warn $_.Exception.Message
        $warnings.Add('Models were not pulled from Hugging Face')
    }
}

# ---- 7. Build the .NET app --------------------------------------------------
if ($SkipBuild) {
    Write-Note 'Skipping dotnet build (-SkipBuild)'
} elseif ($hasDotnet) {
    try {
        $project = Join-Path $Root 'src\YOLOByteTrack.App\YOLOByteTrack.App.csproj'
        Invoke-Checked 'Building YOLOByteTrack.App (dotnet build)' { & dotnet build $project -c Debug -v minimal }
    } catch {
        $problems.Add("dotnet build failed: $($_.Exception.Message)")
    }
} else {
    $warnings.Add('dotnet build skipped (.NET SDK missing)')
}

# ---- Summary ----------------------------------------------------------------
Write-Host ''
Write-Step 'Setup summary'
function Write-Item([string]$Label, [string]$Status, [bool]$Ok) {
    $tag = if ($Ok) { '[ok]  ' } else { '[--]  ' }
    $color = if ($Ok) { 'Green' } else { 'Yellow' }
    Write-Host ("  {0}{1,-26} {2}" -f $tag, $Label, $Status) -ForegroundColor $color
}

Write-Item 'dotnet' $(if ($hasDotnet) { (Get-Command dotnet).Source } else { 'missing' }) $hasDotnet
Write-Item 'node' $(if ($hasNode) { (Get-Command node).Source } else { 'missing' }) $hasNode
Write-Item 'ffmpeg' $(if ($hasFfmpeg) { (Get-Command ffmpeg).Source } else { 'missing' }) $hasFfmpeg
Write-Item 'scripts/.venv' $(if (Test-Path $venvPy) { $venvPy } else { 'missing' }) (Test-Path $venvPy)
Write-Item 'hf CLI' $(if (Test-Path $hfExe) { $hfExe } else { 'missing (run: make setup)' }) (Test-Path $hfExe)
Write-Item 'paintline3d deps' $(if (Test-Path $nodeModules) { 'installed' } else { 'missing' }) (Test-Path $nodeModules)
Write-Item 'mediamtx.exe' $(if (Test-Path (Join-Path $Root 'tools\mediamtx\mediamtx.exe')) { 'ready' } else { 'missing' }) (Test-Path (Join-Path $Root 'tools\mediamtx\mediamtx.exe'))
Write-Item 'paint-line video' $(if (Test-Path $videoPath) { 'data/paint_conveyor.mp4' } else { 'missing (make paintline-render)' }) (Test-Path $videoPath)

$modelStatus = @()
try {
    $manifest = Get-Content (Join-Path $Root 'scripts\models.json') -Raw -Encoding utf8 | ConvertFrom-Json
    $repo = if ($env:HF_REPO) { $env:HF_REPO } elseif ($manifest.hfRepo) { [string]$manifest.hfRepo } else { '' }
    foreach ($file in @($manifest.files | Where-Object { $_ })) {
        $p = Join-Path $Root ((Join-Path ($(if ($manifest.localDir) { $manifest.localDir } else { 'models' })) $file) -replace '/', '\')
        if (Test-Path $p) { $modelStatus += $file }
    }
    $req = @($manifest.required | Where-Object { $_ } | Where-Object { $modelStatus -notcontains $_ })
    $modelText = if ($modelStatus.Count -gt 0) { "$($modelStatus.Count) present: $($modelStatus -join ', ')" } else { 'none' }
    Write-Item 'ONNX models' $modelText ($req.Count -eq 0)
    if ($req.Count -gt 0) {
        if ($repo) {
            Write-Note "  Required model missing: $($req -join ', '). Run: make models (repo: $repo)"
        } else {
            Write-Note '  Hugging Face repo not configured. Put it in scripts/models.json ("hfRepo") or set $env:HF_REPO,'
            Write-Note '  then run: make models   (auth once: scripts\.venv\Scripts\hf.exe auth login)'
        }
    }
} catch {
    Write-Item 'ONNX models' 'manifest unreadable' $false
}

Write-Host ''
if ($warnings.Count -gt 0) {
    Write-Warn 'Notes:'
    foreach ($w in $warnings) { Write-Host "  - $w" -ForegroundColor Yellow }
}
if ($problems.Count -gt 0) {
    Write-Fail 'Setup finished with problems:'
    foreach ($p in $problems) { Write-Host "  - $p" -ForegroundColor Red }
    exit 1
}

Write-Step 'Setup complete. Run: make up'

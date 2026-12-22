# Setup wrapper: run .\setup.ps1 (or .\setup.ps1 -Force) from the repo root.
# See scripts/dev/setup.ps1 for the full option list.
& "$PSScriptRoot\scripts\dev\setup.ps1" @args
exit $LASTEXITCODE

# Build the .NET application.
. "$PSScriptRoot\_common.ps1"

$project = Join-Path $Root 'src\YOLOByteTrack.App\YOLOByteTrack.App.csproj'
Write-Step 'Building YOLOByteTrack.App (Release)'
& dotnet build $project -c Release -v minimal
if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed' }
Write-Step 'Build OK'

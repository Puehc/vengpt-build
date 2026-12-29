$ErrorActionPreference = 'Stop'
$project = 'VentroxManager/VentroxManager.csproj'
Write-Host "Publishing $project ..." -ForegroundColor Cyan
dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
if ($LASTEXITCODE -ne 0) { throw "Publish failed: $project" }
Write-Host 'Done. VentroxManager.exe is in VentroxManager\bin\Release\net8.0-windows\win-x64\publish.' -ForegroundColor Green

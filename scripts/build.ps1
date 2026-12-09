$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/CarnageVideoDownloader/CarnageVideoDownloader.csproj'
$out = Join-Path $root 'dist/portable'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
dotnet publish $project -c Release -r win-x64 --self-contained true -o $out
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
& "$PSScriptRoot/fetch-tools.ps1" -Destination (Join-Path $out 'tools')
Copy-Item "$root/README.md" $out
Copy-Item "$root/THIRD-PARTY.md" $out
Compress-Archive -Path "$out/*" -DestinationPath "$root/dist/CarnageVideoDownloader_Portable_win-x64.zip" -Force

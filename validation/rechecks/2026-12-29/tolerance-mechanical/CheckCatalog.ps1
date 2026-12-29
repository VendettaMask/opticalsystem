$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$job = Join-Path $repo ('artifacts/tolerance-catalog-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $job
Write-Output $job
Copy-Item "$PSScriptRoot/../../2026-12-27/manufacturing-monte-carlo-fixed/Replay.csproj" $job
Copy-Item "$PSScriptRoot/Catalog.cs" "$job/Replay.cs"
dotnet build "$job/Replay.csproj" -c Release --nologo
if ($LASTEXITCODE) { throw 'Build failed' }
dotnet "$job/bin/Release/net10.0/Replay.dll" $repo $job
if ($LASTEXITCODE) { throw 'Catalog check failed' }

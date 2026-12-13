$ErrorActionPreference='Stop'
$env:TMP=$env:TEMP=(New-Item "$PSScriptRoot/bin/tmp" -ItemType Directory -Force).FullName
$work=(New-Item "$PSScriptRoot/bin/checks" -ItemType Directory -Force).FullName
Copy-Item "$PSScriptRoot/bin/host/Full.csproj" -Destination $work
Copy-Item "$PSScriptRoot/Checks.cs","$PSScriptRoot/StratifiedVolume.cs" -Destination $work
dotnet build "$work/Full.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1 -nr:false --nologo
if($LASTEXITCODE){throw 'Checks failed to build'}
dotnet "$work/bin/Release/net10.0/Full.dll" "$PSScriptRoot/checks.json"
if($LASTEXITCODE){throw 'Sample invariants failed'}

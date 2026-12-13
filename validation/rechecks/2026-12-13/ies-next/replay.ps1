$ErrorActionPreference='Stop'
$env:TEMP=$env:TMP=(New-Item "$PSScriptRoot/bin/temp" -Force -ItemType Directory).FullName
$env:DOTNET_PROCESSOR_COUNT=6
Push-Location $PSScriptRoot
try {
$base=(Resolve-Path ../nsc-audit).Path
$build=(New-Item bin/isolated -ItemType Directory -Force).FullName
$repo=(Resolve-Path ../../../..).Path
dotnet build "$repo/src/OpticalSystemDesign.Application/OpticalSystemDesign.Application.csproj" -c Release --artifacts-path $build -m:1 -nr:false -p:UseSharedCompilation=false -p:NuGetAudit=false --nologo
if($LASTEXITCODE){throw 'Isolated Application build failed'}
$out=(New-Item bin/replay -ItemType Directory -Force).FullName
$replay=(Get-Content "$base/Replay.cs" -Raw).Replace('Path.GetFullPath("../../../..")','Path.GetFullPath("../../../../../..")').Replace('"src/OpticalSystemDesign.App/bin/Release/net10.0"','"validation/rechecks/2026-12-13/ies-next/bin/isolated/bin/OpticalSystemDesign.Application/release"')
$replay|Set-Content "$out/Replay.cs" -Encoding utf8
((Get-Content "$base/Check.csproj" -Raw).Replace('../../../../src/OpticalSystemDesign.App/bin/Release/net10.0/','../isolated/bin/OpticalSystemDesign.Application/release/') -replace ' *<Reference Include="SkiaSharp" [^>]+/>','')|Set-Content "$out/Check.csproj" -Encoding utf8
Copy-Item "$base/grids.json" -Destination "$out/grids.json"
Set-Location $out
dotnet run -c Release --project Check.csproj -p:NuGetAudit=false -- 103
if($LASTEXITCODE -or (Test-Path 'app-failure-103.txt')){throw 'Replay failed'}
Copy-Item -LiteralPath "app-103.json.gz" -Destination "$PSScriptRoot/app-103.json.gz"
Set-Location $PSScriptRoot
dotnet build Launch.csproj -c Release --artifacts-path bin/launch -p:NuGetLockFilePath="$PSScriptRoot/bin/launch.lock.json" -p:NuGetAudit=false -m:1 -nr:false -p:UseSharedCompilation=false --nologo
if($LASTEXITCODE){throw 'Launch probe build failed'}
dotnet bin/launch/bin/Launch/release/OpticalSystemDesign.Tests.dll $repo bin/launch.dat
if($LASTEXITCODE){throw 'Launch recording failed'}
} finally { Pop-Location }

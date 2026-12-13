$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot/../../../../..").Path
$env:TEMP=(New-Item "$PSScriptRoot/bin/tmp" -ItemType Directory -Force).FullName
$env:TMP=$env:TEMP
$env:DOTNET_PROCESSOR_COUNT=5
$src="$repo/src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX"
$build="$PSScriptRoot/bin/prefix"
dotnet build "$PSScriptRoot/launch/Launch.csproj" -c Release --artifacts-path $build -p:NuGetAudit=false -p:UseSharedCompilation=false -nr:false -m:1 --nologo
if($LASTEXITCODE){ throw 'Diagnostic build failed' }
foreach($state in 'before','after'){
    $out=(New-Item "$build/$state" -ItemType Directory -Force).FullName
    Copy-Item "$build/bin/Launch/release/*" -Destination $out
    Copy-Item "$PSScriptRoot/bin/$state/OpticalSystemDesign.Core.dll" -Destination $out -Force
    dotnet "$out/Launch.dll" "$src" "$out/data.json"
    if($LASTEXITCODE){ throw 'Capture failed' }
}

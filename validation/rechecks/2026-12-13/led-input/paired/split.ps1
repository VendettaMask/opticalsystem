param([ValidateSet('prepare','split','control','split-off','control-off','prefix')][string]$Stage='prepare')
$ErrorActionPreference='Stop'
$base=Split-Path $PSScriptRoot
$repo=(Resolve-Path "$base/../../../..").Path
$env:TEMP=(New-Item "$PSScriptRoot/bin/tmp" -ItemType Directory -Force).FullName
$env:TMP=$env:TEMP
$env:DOTNET_PROCESSOR_COUNT=5
$env:LED_ASSETS="$repo/src/OpticalSystemDesign.App"
$work="$PSScriptRoot/bin/split-build"
if($Stage -eq 'prepare'){
    $core='OpticalSystemDesign.Core'
    $src=(New-Item "$work/src/$core" -ItemType Directory -Force).FullName
    $resources=(New-Item "$work/third_party/colorimetry" -ItemType Directory -Force).FullName
    Copy-Item "$repo/third_party/colorimetry/CIE_xyz_1931_2deg.csv" -Destination $resources
    Get-ChildItem "$repo/src/$core" | Where-Object { $_.Name -notin ('obj','bin') } | ForEach-Object {
        Copy-Item $_.FullName -Recurse -Destination $src -Force
    }
    $path="$src/NonSequential/NonSequentialTracingEngine.cs"
    $prior=Get-Content $path -Raw
    $hash=(Get-FileHash $path).Hash
    $start='        var random = new Random(settings.RandomSeed);'
    $split=@'
        // Preserve launch order across changes to the number of scattering events.
        var emission = new Random(settings.RandomSeed);
        var random = settings.TraceSurfaceScattering ? new Random(ScatterSeed(settings.RandomSeed)) : emission;
        static int ScatterSeed(int seed)
        {
            // SplitMix64 first output, folded to Random's nonnegative seed domain.
            unchecked
            {
                ulong x = (uint)seed + 0x9E3779B97F4A7C15UL;
                x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
                x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
                return (int)((x ^ (x >> 31)) & 0x7FFFFFFFUL);
            }
        }
'@
    $oldCall='GenerateSourceRays(document, request, settings, random)'
    if(!$prior.Contains($start) -or !$prior.Contains($oldCall)){throw 'Unexpected tracer baseline'}
    $changed=$prior.Replace($start,$split).Replace($oldCall,'GenerateSourceRays(document, request, settings, emission)')
    $full="$PSScriptRoot/bin/harness/Program.cs"
    $off=(New-Item "$work/off" -ItemType Directory -Force).FullName
    $shared=(Get-Content $full -Raw)
    $disable=$shared.Replace('var original=doc.Clone();','doc.TraceSettings=doc.TraceSettings with {TraceSurfaceScattering=false};var original=doc.Clone();')
    if($disable -eq $shared){throw 'No disable setting injected'}
    Set-Content "$off/Program.cs" $disable -Encoding utf8
    Copy-Item "$PSScriptRoot/bin/harness/Full.csproj" -Destination $off
    dotnet build "$off/Full.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1 -nr:false --nologo
    if($LASTEXITCODE){throw 'Harness build failed'}
    foreach($item in ('control','split')){
        if($item -eq 'split'){[IO.File]::WriteAllText($path,$changed)}
        dotnet build "$src/$core.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1 -nr:false --nologo
        if($LASTEXITCODE){throw 'Core build failed'}
        foreach($k in ($item,"$item-off")){
            $run=(New-Item "$PSScriptRoot/bin/$k" -ItemType Directory -Force).FullName
            if($k -eq $item){Copy-Item "$PSScriptRoot/bin/harness/bin/Release/net10.0/*" -Destination $run}
            else{Copy-Item "$off/bin/Release/net10.0/*" -Destination $run}
            Copy-Item "$src/bin/Release/net10.0/$core.dll" -Destination $run -Force
        }
    }
    [ordered]@{baselineTracer=$hash;splitTracer=(Get-FileHash $path).Hash;hostOn=(Get-FileHash "$PSScriptRoot/bin/split/Full.dll").Hash;hostOff=(Get-FileHash "$PSScriptRoot/bin/split-off/Full.dll").Hash} |ConvertTo-Json|Set-Content "$PSScriptRoot/build.json" -Encoding utf8
    return
}
if($Stage -eq 'prefix'){
    foreach($key in 'control','split'){
        $out=(New-Item "$PSScriptRoot/bin/prefix/$key" -ItemType Directory -Force).FullName
        Copy-Item "$PSScriptRoot/bin/prefix/bin/Launch/release/*" -Destination $out
        Copy-Item "$PSScriptRoot/bin/$key/OpticalSystemDesign.Core.dll" -Destination $out -Force
        dotnet "$out/Launch.dll" "$env:LED_ASSETS/Assets/NonSequentialExamples/Sources/led_model.ZMX" "$out/data.json"
        if($LASTEXITCODE){throw 'Capture failed'}
    }
    return
}
Push-Location "$PSScriptRoot/bin/$Stage"
try{
    if($Stage.EndsWith('-off')){ dotnet .\Full.dll fixed |Tee-Object "$PSScriptRoot/$Stage.log" }
    else {dotnet .\Full.dll fixed edited reopened |Tee-Object "$PSScriptRoot/$Stage.log"}
    if($LASTEXITCODE){throw 'Trace failed'}
}finally{ Pop-Location }

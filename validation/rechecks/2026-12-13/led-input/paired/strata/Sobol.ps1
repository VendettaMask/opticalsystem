param([ValidateSet('prepare','reference','trial')][string]$Stage='prepare')
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot/../../../../../..").Path
$base=Split-Path $PSScriptRoot
$work="$PSScriptRoot/bin/sobol"
$env:TMP=$env:TEMP=(New-Item "$work/tmp" -ItemType Directory -Force).FullName
$env:DOTNET_PROCESSOR_COUNT=5
$env:LED_ASSETS="$repo/src/OpticalSystemDesign.App"
if($Stage -eq 'prepare'){
    Copy-Item "$base/bin/harness/Full.csproj" -Destination $work
    $old=Get-Content "$base/bin/harness/Program.cs" -Raw
    $replace=@'
 var sourceItem = doc.Objects.Single(item => item.Parameters is SourceVolumeRectangleParameters);
 var sourceParams=(SourceVolumeRectangleParameters)sourceItem.Parameters;
 doc.Replace(sourceItem.Id,sourceItem with {Parameters=sourceParams with {
     Physics=(sourceParams.Physics??new NonSequentialSourcePhysics()) with {UseSobolSampling=true}
 }});
 var original=doc.Clone();
'@
    if(!$old.Contains('var original=doc.Clone();')){throw 'Unexpected template'}
    $old.Replace('var original=doc.Clone();',$replace) | Set-Content "$work/Program.cs" -Encoding utf8
    dotnet build "$work/Full.csproj" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1 -nr:false --nologo
    if($LASTEXITCODE){throw 'Build failed'}
    foreach ($k in ('reference','trial')){
        $run=(New-Item "$work/bin/$k" -ItemType Directory -Force).FullName
        Copy-Item "$work/bin/Release/net10.0/*" -Destination $run
        $loc=if($k -eq 'reference'){"$base/bin/control"}else{"$PSScriptRoot/bin/host/bin/Release/net10.0"}
        Copy-Item "$loc/OpticalSystemDesign.Core.dll" -Destination $run -Force
    }
    return
}
Push-Location "$work/bin/$Stage"
try{
   dotnet .\Full.dll fixed |Tee-Object "$PSScriptRoot/sobol-$Stage.log"
   if($LASTEXITCODE){throw 'Trace failed'}
}finally{Pop-Location}

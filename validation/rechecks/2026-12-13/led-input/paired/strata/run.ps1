param([ValidateSet('prepare','strata','unchanged')][string]$Stage='prepare')
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot/../../../../../..").Path
$work="$PSScriptRoot/bin"
$env:TMP=$env:TEMP=(New-Item "$work/tmp" -ItemType Directory -Force).FullName
$env:DOTNET_PROCESSOR_COUNT=5
$env:LED_ASSETS="$repo/src/OpticalSystemDesign.App"
if($Stage -eq 'prepare'){
    python -B "$PSScriptRoot/prepare.py"
    if($LASTEXITCODE){throw 'prepare failed'}
    foreach ($project in ('src/OpticalSystemDesign.Core/OpticalSystemDesign.Core.csproj','host/Full.csproj')){
        dotnet build "$work/$project" -c Release -p:NuGetAudit=false -p:UseSharedCompilation=false -m:1 -nr:false --nologo
        if($LASTEXITCODE){ throw 'build failed' }
    }
    return
}
$env:STRATA=if($Stage -eq 'strata'){'1'}else{'0'}
Push-Location (New-Item "$work/$Stage" -ItemType Directory -Force).FullName
try{
    if($Stage -eq 'strata'){dotnet "$work/host/bin/Release/net10.0/Full.dll" fixed edited reopened |Tee-Object "$PSScriptRoot/$Stage.log"}
    else{dotnet "$work/host/bin/Release/net10.0/Full.dll" fixed |Tee-Object "$PSScriptRoot/$Stage.log"}
    if($LASTEXITCODE){throw 'Trace failed'}
}finally{Pop-Location}

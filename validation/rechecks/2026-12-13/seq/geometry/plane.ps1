param([string]$Dll,[string]$Tag='before')
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../../../..").Path
if(!$Dll){$Dll=Join-Path $root 'src/OpticalSystemDesign.Core/bin/Release/net10.0/OpticalSystemDesign.Core.dll'}
$loaded=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $Dll)))
if($loaded.ManifestModule.ModuleVersionId -ne [OpticalSystemDesign.Core.Optic].Assembly.ManifestModule.ModuleVersionId){
    throw 'Use a new PowerShell process for each assembly version.'
}
$study=Join-Path $root 'artifacts/validation/accuracy-20261212/study'
if((Get-FileHash $Dll).Hash -ne (Get-Content "$PSScriptRoot/$Tag.json" -Raw|ConvertFrom-Json).assembly){throw "Wrong Core digest"}
$reader = [OpticalSystemDesign.Core.FileIO.ZemaxZmxImporter]::new()
$cases=Get-Content "$PSScriptRoot/inputs.json" -Raw | ConvertFrom-Json
$results=foreach($t in ($cases|Where-Object mode -eq 1)){
    $name="$($t.id)-1"
    $file="$PSScriptRoot/obj/$name.zmx"
    if((Get-FileHash $file).Hash -ne $t.source){throw "Source $name"}
    $optic=$reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult().Configurations[0]
    $tracer=$optic.SequentialRayTracer
    $v=(Get-Content "$study/analyses/$('{0:D4}' -f $t.id)/data.json" -Raw | ConvertFrom-Json -AsHashtable)['values']
    $wave=$optic.Wavelengths[$v.WavelengthNumber-1].Micrometers
    function Get-LensHit($x,$y){
        $bundle=$tracer.RayGenerator.GenerateGeneric(0,1,$x,$y,$wave,$optic.RayAimingEnabled)
        $result=$tracer.Trace($bundle)
        try{return $result.RayHistories[0] | Where-Object SurfaceNumber -eq 1}
        finally{if($result -is [IDisposable]){$result.Dispose()}}
    }
    $chief=Get-LensHit 0 0
    foreach($fan in 'T','S'){
        for($i=-20;$i -le 20;$i++){
            if($fan -eq 'T'){$hit=Get-LensHit 0 ($i/20)}else{$hit=Get-LensHit ($i/20) 0}
            if(!$hit -or !$chief){throw "No focal hit"}
            $v=$hit.Position-$chief.Position
            $actual=$hit.PhaseInclusiveOpticalPathLength-$chief.PhaseInclusiveOpticalPathLength
            $plane=$v.X*$chief.Direction.X+$v.Y*$chief.Direction.Y+$v.Z*$chief.Direction.Z
            [pscustomobject]@{name=$name;wave=$wave;fan=$fan;node=$i;plane=$plane;phase=$actual;error=($actual-$plane);directionDelta=($hit.Direction-$chief.Direction).Length}
        }
    }
}
$results | Export-Csv "$PSScriptRoot/$Tag-plane.csv"

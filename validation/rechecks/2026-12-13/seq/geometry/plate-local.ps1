param([string]$Dll=(Join-Path $PSScriptRoot 'bin/pencil/OpticalSystemDesign.Core.dll'))
$ErrorActionPreference='Stop'
$loaded=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $Dll)))
if($loaded.ManifestModule.ModuleVersionId -ne [OpticalSystemDesign.Core.Optic].Assembly.ManifestModule.ModuleVersionId){throw 'Restart PowerShell for each assembly.'}
$reader=[OpticalSystemDesign.Core.FileIO.ZemaxZmxImporter]::new()
function Measure-PlateRay($optic) {
    $wavelength=($optic.Wavelengths|Where-Object IsPrimary).Micrometers
    $tracer=$optic.SequentialRayTracer
    $frame=$optic.SurfaceGroup.Items[-1].CoordinateSystem
    $diameter=$optic.Paraxial.EstimateEntrancePupilDiameter()
    $fieldStep=1e-4
    $height=$diameter*$fieldStep
    $slopes=@(foreach($py in 0,(2*$fieldStep),(-2*$fieldStep),$fieldStep,(4*$fieldStep)){
        $launch=$tracer.RayGenerator.GenerateGeneric(0,0,0,$py,$wavelength,$false)
        $image=$tracer.TraceFinalSamples($launch)[0]
        if(!$image -or $image.Vignetted -or !($image.Intensity -gt 0)){throw 'Probe blocked'}
        $u=$frame.ToLocalDirection($image.Direction)
        $u.Y/$u.Z
    })
    $first=([OpticalSystemDesign.Core.Analysis.FirstOrderAnalysis]::new($optic)).GenerateData().Values
    return [ordered]@{wave=$wavelength;epd=$diameter;probeHeight=$height;slopes=$slopes;centeredEFL=$first.EffectiveFocalLength;centeredF=$first.FNumber;
        oneSidedEFL=-$height/$slopes[1];oneSidedF=[math]::Abs($height/$slopes[1])/$diameter;
        halfStepEFL=-$height/2/$slopes[3];doubleStepEFL=-2*$height/$slopes[4];
        differentialEFL=-2*$height/($slopes[1]-$slopes[2])}
}
$out=[ordered]@{assembly=(Get-FileHash $Dll).Hash;results=@()}
foreach($i in 0..11){
    $file=Join-Path $PSScriptRoot "obj/plate/plate$i.zmx"
    $set=$reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult()
    if($set.Configurations.Count -ne 2){throw 'Configuration count changed'}
    $data=[ordered]@{id=$i;sha256=(Get-FileHash $file).Hash;configurations=@()}
    foreach($optic in $set.Configurations){
        $first=Measure-PlateRay $optic
        $again=Measure-PlateRay ([OpticalSystemDesign.Core.Optic]::FromSnapshot($optic.ToSnapshot()))
        if(($first|ConvertTo-Json -Depth 4) -ne ($again|ConvertTo-Json -Depth 4)){throw "Snapshot mismatch $i"}
        $data.configurations+=$first
    }
    $out.results+=$data
}
$out|ConvertTo-Json -Depth 9|Set-Content "$PSScriptRoot/plate-local.json"
$root=(Resolve-Path "$PSScriptRoot/../../../../..").Path
$requests=Get-Content "$root/artifacts/validation/accuracy-20261212/study/rows.json" -Raw|ConvertFrom-Json -AsHashtable
$examples=foreach($id in 95,125,155,185,215,237,259,281){
    $row=$requests[$id-1]
    $file=Join-Path $root "src/OpticalSystemDesign.App/Assets/SequentialExamples/$($row.lens)"
    $optic=$reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult().Configurations[$row.configuration-1]
    $coords=@(Get-Content -LiteralPath $file | Where-Object {$_ -match '^\s*TYPE\s+COORDBRK'}).Count
    $m=Measure-PlateRay $optic
    $report=Get-Content -LiteralPath (Join-Path $row.legacyPath 'native/data.txt') -Encoding Unicode -Raw
    $native=[regex]::Match($report,'有效焦距\s*:\s*([^\s]+)')
    if(!$native.Success){throw "Missing report $id"}
    [pscustomobject]@{id=$id;lens=$row.lens;config=$row.configuration;coordinateBreaks=$coords;source=(Get-FileHash $file).Hash;
        nativePrintedMm=[double]$native.Groups[1].Value;centeredMm=$m.centeredEFL;oneSidedMm=$m.oneSidedEFL;chiefSlope=$m.slopes[0];probeSlope=$m.slopes[1]}
}
$examples|Export-Csv "$PSScriptRoot/plate-scope.csv"

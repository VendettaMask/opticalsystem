param([string]$Dll=(Join-Path $PSScriptRoot 'bin/plate/OpticalSystemDesign.Core.dll'))
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$loaded=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $Dll)))
if($loaded.ManifestModule.ModuleVersionId -ne [OpticalSystemDesign.Core.Optic].Assembly.ManifestModule.ModuleVersionId){throw 'Restart PowerShell for each assembly.'}
$reader=[OpticalSystemDesign.Core.FileIO.ZemaxZmxImporter]::new()
$native=Get-Content "$PSScriptRoot/plate-native.json" -Raw|ConvertFrom-Json -AsHashtable
$rays=Get-Content "$PSScriptRoot/plate-local.json" -Raw|ConvertFrom-Json -AsHashtable
$rules=(Get-Content "$PSScriptRoot/residual-errors.json" -Raw|ConvertFrom-Json -AsHashtable)['125'].policy
function Get-VerifiedReport($optic) {
    $data=([OpticalSystemDesign.Core.Analysis.FirstOrderAnalysis]::new($optic)).GenerateData().Values
    $reopened=[OpticalSystemDesign.Core.Optic]::FromSnapshot($optic.ToSnapshot())
    $copy=([OpticalSystemDesign.Core.Analysis.FirstOrderAnalysis]::new($reopened)).GenerateData().Values
    if(($data|ConvertTo-Json) -cne ($copy|ConvertTo-Json)){throw 'Snapshot report mismatch'}
    if($data.IncludesChiefRayWalkOff -or $data.FirstOrderReferenceConvention -cne 'CenteredVertexOrdinaryIndexV1'){throw 'Definition changed'}
    return $data
}
function Get-Comparison($data,$reference,$measured) {
    if($reference.EFL -ne $reference.EFFL -or $measured.epd -ne $reference.epd){throw 'Invalid control'}
    if($data.EffectiveFocalLength -ne $measured.centeredEFL -or $data.FNumber -ne $measured.centeredF){throw 'Centered output changed'}
    if($data.WalkOffProbeHeightMillimeters -ne $measured.probeHeight -or
        $data.WalkOffProbeChiefSlopeY -ne $measured.slopes[0] -or $data.WalkOffProbeSlopeY -ne $measured.slopes[1] -or
        $data.WalkOffProbeFocalLengthMillimeters -ne $measured.oneSidedEFL -or $data.WalkOffProbeFNumber -ne $measured.oneSidedF){throw 'Ray mismatch'}
    $nativeRatio=[math]::Abs($reference.EFL)/$reference.epd
    $df=[math]::Abs($data.WalkOffProbeFocalLengthMillimeters-$reference.EFL)
    $dr=[math]::Abs($data.WalkOffProbeFNumber-$nativeRatio)
    $g=$rules.EffectiveFocalLength
    if(![double]::IsFinite($df) -or $df -gt ($g.absolute+$g.relative*[math]::Abs($reference.EFL))){throw 'EFL outside gate'}
    $g=$rules.FNumber
    if(![double]::IsFinite($dr) -or $dr -gt ($g.absolute+$g.relative*$nativeRatio)){throw 'Ratio outside gate'}
    return [ordered]@{nativeEfl=$reference.EFL;nativeEflOverEpd=$nativeRatio;absDeltaMm=$df;absDeltaRatio=$dr}
}
if($native.results.Count -ne 12 -or $rays.results.Count -ne 12){throw 'Incomplete controls'}
$out=[ordered]@{assembly=(Get-FileHash $Dll).Hash;variants=@();sourceControls=@()}
foreach($i in 0..11){
    $file=Join-Path $PSScriptRoot "obj/plate/plate$i.zmx"
    $set=$reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult()
    $original=$native.results[$i]
    $actual=$rays.results[$i]
    $sha=(Get-FileHash $file).Hash
    if($set.Configurations.Count -ne 2 -or $sha -ne $original.sha256 -or $sha -ne $actual.sha256 -or
        $i -ne $original.id -or $i -ne $actual.id){throw "Variant mismatch $i"}
    foreach($k in 0,1){
        $data=Get-VerifiedReport $set.Configurations[$k]
        $comparison=Get-Comparison $data $original.configurations[$k] $actual.configurations[$k]
        $out.variants+=[ordered]@{id=$i;sha256=$sha;config=1+$k;report=$data;comparison=$comparison}
    }
}
$root=(Resolve-Path "$PSScriptRoot/../../../../..").Path
foreach($entry in (Import-Csv "$PSScriptRoot/plate-scope.csv")){
    $file=Join-Path $root "src/OpticalSystemDesign.App/Assets/SequentialExamples/$($entry.lens)"
    $sha=(Get-FileHash $file).Hash
    if($sha -ne $entry.source){throw 'Original changed'}
    $k=[int]$entry.config-1
    $data=Get-VerifiedReport ($reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult().Configurations[$k])
    if($data.EffectiveFocalLength -ne [double]$entry.centeredMm){throw 'Centered EFL changed'}
    $comparison=$null
    if($sha -eq $native.inputSha256){
        $comparison=Get-Comparison $data $native.results[0].configurations[$k] $rays.results[0].configurations[$k]
    }elseif(@($data.Keys|Where-Object {$_ -like 'WalkOffProbe*'}).Count){throw 'Prism exposed a plate measurement'}
    $out.sourceControls+=[ordered]@{request=[int]$entry.id;sha256=$sha;config=1+$k;report=$data;comparison=$comparison}
}
if($out.sourceControls.Count -ne 8){throw 'Missing source controls'}
$out|ConvertTo-Json -Depth 9|Set-Content "$PSScriptRoot/plate-product.json"
foreach($k in 1,2){
    $subset=$out.variants|Where-Object config -eq $k
    $df=($subset.comparison.absDeltaMm|Measure-Object -Maximum).Maximum
    $dr=($subset.comparison.absDeltaRatio|Measure-Object -Maximum).Maximum
    Write-Output "Configuration $k n=$($subset.Count), maximum EFL error=$df mm, maximum ratio error=$dr"
}

param([string]$Dll=(Join-Path $PSScriptRoot 'bin/core/OpticalSystemDesign.Core.dll'),[string]$Tag='original')
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../../../..").Path
$loaded=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $Dll)))
if($loaded.ManifestModule.ModuleVersionId -ne [OpticalSystemDesign.Core.Optic].Assembly.ManifestModule.ModuleVersionId){
    throw 'Use a new PowerShell process for each assembly version.'
}
$study=Join-Path $root 'artifacts/validation/accuracy-20261212/study'
$reader=[OpticalSystemDesign.Core.FileIO.ZemaxZmxImporter]::new()
$requests=Get-Content "$study/rows.json" -Raw | ConvertFrom-Json -AsHashtable
$out=[ordered]@{assembly=(Get-FileHash $Dll).Hash}
foreach($id in 347,369){
    $row=$requests[$id-1]
    $file=Join-Path $root "src/OpticalSystemDesign.App/Assets/SequentialExamples/$($row.lens)"
    $optic=$reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult().Configurations[$row.configuration-1]
    $v=(Get-Content "$study/analyses/$('{0:D4}' -f $id)/data.json" -Raw | ConvertFrom-Json -AsHashtable)['values']
    foreach($density in $v.PupilSampling,128,256) {
        $r=[ordered]@{source=(Get-FileHash $file).Hash;configuration=$row.configuration;lens=$row.lens}
        $params=[OpticalSystemDesign.Core.Analysis.MtfComputationSettings]::new($density,$v.ImageSampling,($v.ImageDeltaMicrometers/1000),$density,'uniform',$true,$v.UsePolarization,$true,$true,$false)
        $a=[OpticalSystemDesign.Core.Analysis.MtfThroughFocusAnalysis]::new($optic,'Huygens',$v.FrequencyInput,$v.DeltaFocus,$v.Steps,$params,$v.WavelengthNumber,$v.FieldNumber,$v.Type,$v.UseDashes).GenerateData()
        $r.values=$a.Values
        $r.curves=@(foreach($s in $a.SeriesList){[ordered]@{x=@($s.Points.X);y=@($s.Points.Y)}})
        if($r.curves.Count -ne 2){throw "Missing results $id $density $($a.OutcomeReason)"}
        $out["$id-$density"]=$r
    }
}
$out|ConvertTo-Json -Depth 10|Set-Content "$PSScriptRoot/dual-zone-$Tag.json"

param([Parameter(Mandatory)][string]$Dll,[Parameter(Mandatory)][string]$Tag)
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../../../..").Path
$loaded=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $Dll)))
if($loaded.ManifestModule.ModuleVersionId -ne [OpticalSystemDesign.Core.Optic].Assembly.ManifestModule.ModuleVersionId){throw 'Restart PowerShell for each assembly.'}
$study="$root/artifacts/validation/accuracy-20261212/study"
$reader=[OpticalSystemDesign.Core.FileIO.ZemaxZmxImporter]::new()
$requests=Get-Content "$study/rows.json" -Raw | ConvertFrom-Json -AsHashtable
$out=[ordered]@{assembly=(Get-FileHash $Dll).Hash;items=@()}
foreach($row in ($requests|Where-Object key -eq 'Relative Illumination')){
    $id=[int]$row.index
    $record="$study/analyses/$('{0:D4}' -f $id)/data.json"
    if(!(Test-Path $record)){continue}
    $v=(Get-Content $record -Raw | ConvertFrom-Json -AsHashtable)['values']
    if($v.MaxFieldDegrees -ne 0){continue}
    $file=Join-Path $root "src/OpticalSystemDesign.App/Assets/SequentialExamples/$($row.lens)"
    $optic=$reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult().Configurations[$row.configuration-1]
    $optic.RayAimingEnabled=$row.run.request.useRayAiming
    $v.ScanDirection=$row.run.request.fieldScanDirection
    $densities=if($id -eq 954){5,10,20,40}else{$v.RayDensity}
    foreach($den in $densities){
        function Invoke-Case($o){
            $report=[OpticalSystemDesign.Core.Analysis.RelativeIlluminationAnalysis]::new($o,$den,$v.FieldDensity,$v.WavelengthNumber,$v.ScanDirection,$v.RemoveVignettingFactors,$v.UsePolarization,$v.IncludesScalarTransmission,$v.IlluminationSampling).GenerateData()
            $a=$report.Values
            [ordered]@{physicalDegrees=$a.MaxFieldDegrees;plotDegrees=$a.PlotMaximumFieldDegrees;axis=$a.PhysicalAxisRelativeIllumination;normalization=$a.Normalization;
                x=$report.PlotSeries[0].Points.X;ri=$report.PlotSeries[0].Points.Y;efno=$a.EffectiveFNumbers;area=$a.RawProjectedCosineArea;valid=$a.ValidRayCounts;sampled=$a.SampledPupilNodeCounts}
        }
        $r=[ordered]@{id=$id;source=(Get-FileHash $file).Hash;configuration=$row.configuration;lens=$row.lens;density=$den}
        try {
            $r.data=Invoke-Case $optic
            if($id -eq 954){
                $again=Invoke-Case ([OpticalSystemDesign.Core.Optic]::FromSnapshot($optic.ToSnapshot()))
                if(($r.data|ConvertTo-Json -Depth 4) -ne ($again|ConvertTo-Json -Depth 4)){throw 'Snapshot mismatch'}
                $r.reopened=$true
            }
        }catch{
            if($id -eq 954){throw}
            $r.error=$_.Exception.GetBaseException().Message
        }
        $out.items+=$r
        Write-Output "$id $den $($r.data.normalization) $($r.error)"
    }
}
$out|ConvertTo-Json -Depth 8 -Compress|Set-Content "$PSScriptRoot/$Tag.json"

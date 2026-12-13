param([string]$Dll=(Join-Path $PSScriptRoot 'bin/core/OpticalSystemDesign.Core.dll'))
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
foreach($id in 125,847,954,2216,2220){
    $row=$requests[$id-1]
    $file=Join-Path $root "src/OpticalSystemDesign.App/Assets/SequentialExamples/$($row.lens)"
    $optic=$reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult().Configurations[$row.configuration-1]
    $v=(Get-Content "$study/analyses/$('{0:D4}' -f $id)/data.json" -Raw | ConvertFrom-Json -AsHashtable)['values']
    $r=[ordered]@{source=(Get-FileHash $file).Hash;configuration=$row.configuration;lens=$row.lens}
    if($id -in 125,847){
        $r.values=[OpticalSystemDesign.Core.Analysis.FirstOrderAnalysis]::new($optic).GenerateData().Values
    }elseif($id -eq 954){
        $r.values=[OpticalSystemDesign.Core.Analysis.RelativeIlluminationAnalysis]::new($optic,$v.RayDensity,$v.FieldDensity,$v.WavelengthNumber,$v.ScanDirection,$v.RemoveVignettingFactors,$v.UsePolarization,$v.IncludesScalarTransmission,$v.IlluminationSampling).GenerateData().Values
    }else{
        $current=[OpticalSystemDesign.Core.Analysis.OpticalPathDifferenceAnalysis]::new($optic,0,$v.NumberOfRaysEachSide,$false,$v.VignettedPupil,$v.CheckApertures,$v.WavelengthNumber,$v.FieldNumber,-1).GenerateData()
        $r.fans=@(foreach($pane in $current.PlotPanes){foreach($s in $pane.Series){[ordered]@{x=@($s.Points.X);y=@($s.Points.Y)}}})
        $r.wave=$optic.Wavelengths[$v.WavelengthNumber-1].Micrometers
    }
    $out[[string]$id]=$r
}
$out|ConvertTo-Json -Depth 12|Set-Content "$PSScriptRoot/residuals.json"

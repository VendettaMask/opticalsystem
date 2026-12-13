param([string]$Dll=(Join-Path $PSScriptRoot 'bin/footprint/OpticalSystemDesign.Core.dll'), [string]$Tag='corrected',[int]$Tier=0)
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
$ids=944,948,950,953,340,342,344,347,362,364,366,369,444,446,448,451,2158,2160,2162,2165,736,1366,2180,2114,1072,946,102,132,162,192,310,384,422,474,556,586,616,676,706,766,788,810,876,968,990,1012,1042,1094,1116,1138,1160,1182,1204,1226,1270,1292,1322,1344,1388,1410,1460,1498,1528,1598,1628,1658,1696,1734,1764,1786,1808,1838,1868,1898,1928,1958,1988,2018,2048,2070,2092,2136,2202,2228,2250,2272,2302,2358,2380,2402,2432,2470,2500,2522,2544,2566,2596,2618,2640,2678,2700,2722,2744,2766,2788,2810,2832,2854,2876,2898,2920,2942,2972,3002
if($Tier -gt 0){$ids=950}
foreach($id in ($ids|Select-Object -Unique)){
    $row=$requests[$id-1]
    $file=Join-Path $root "src/OpticalSystemDesign.App/Assets/SequentialExamples/$($row.lens)"
    $v=(Get-Content "$study/analyses/$('{0:D4}' -f $id)/data.json" -Raw | ConvertFrom-Json -AsHashtable)['values']
    if($v.ImageSpaceAfocal -or $v.ImageSize -gt 32){continue}
    $optic=$reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult().Configurations[$row.configuration-1]
    $r=[ordered]@{source=(Get-FileHash $file).Hash;configuration=$row.configuration;lens=$row.lens}
    if($Tier -gt 0){$v.PupilSampling=$Tier;$v.NumRays=$Tier}
    $pitch=$v.ImageDeltaMicrometers/1000
    $a=switch($row.key) {
      'Wavefront' {[OpticalSystemDesign.Core.Analysis.WavefrontAnalysis]::new($optic,15,65,64,1,1,$false,0,1,'无',$false,$true,-1,'表面',0,0,1,'Wavefront',$false,[OpticalSystemDesign.Core.Analysis.ExitPupilGeometryMode]::WorkingFNumber,$true,$false).GenerateData()}
      'Huygens PSF' {[OpticalSystemDesign.Core.Analysis.HuygensPsfAnalysis]::new($optic,$v.PupilSampling,$v.ImageSize,$pitch,$v.WavelengthNumber,$v.FieldNumber,$v.RotationDegrees,$v.Type,$v.DisplayAs,$v.UsePolarization,$v.Normalized,$v.UseCentroid).GenerateData()}
      'Huygens PSF Cross Section' {[OpticalSystemDesign.Core.Analysis.HuygensPsfCrossSectionAnalysis]::new($optic,$v.PupilSampling,$v.ImageSize,$pitch,$v.WavelengthNumber,$v.FieldNumber,$v.ProfileType,$v.UsePolarization,$v.UseCentroid).GenerateData()}
      'Huygens MTF' {[OpticalSystemDesign.Core.Analysis.HuygensMtfAnalysis]::new($optic,$v.NumRays,$v.ImageSize,$pitch,$null,$v.MaximumFrequency,$v.WavelengthNumber,$v.FieldNumber,$true).GenerateData()}
      'Huygens Through Focus MTF' {
        $params=[OpticalSystemDesign.Core.Analysis.MtfComputationSettings]::new($v.PupilSampling,$v.ImageSampling,$pitch,$v.PupilSampling,'uniform',$true,$v.UsePolarization,$true,$true,$false)
        [OpticalSystemDesign.Core.Analysis.MtfThroughFocusAnalysis]::new($optic,'Huygens',$v.FrequencyInput,$v.DeltaFocus,$v.Steps,$params,$v.WavelengthNumber,$v.FieldNumber,$v.Type,$v.UseDashes).GenerateData()
      }
      default {throw "Unknown $id"}
    }
    if($row.key -eq 'Wavefront'){$r.xy=@(foreach($pt in $a.Series.Points){,@($pt.X,$pt.Y,$pt.Value)});$r.info=$a.Values}
    elseif($row.key -eq 'Huygens PSF'){$r.grid=@($a.Series.Points.Value)}
    else {$r.curves=@(foreach($s in $a.SeriesList){[ordered]@{x=@($s.Points.X);y=@($s.Points.Y)}})}
    $out[[string]$id]=$r
    if($Tier -gt 0){$out|ConvertTo-Json -Depth 10 -Compress|Set-Content "$PSScriptRoot/obj/huygens-$Tag-$Tier.json";Write-Host "$id $Tier done"}
}
if(!$Tier){$out|ConvertTo-Json -Depth 10 -Compress|Set-Content "$PSScriptRoot/obj/huygens-$Tag.json"}



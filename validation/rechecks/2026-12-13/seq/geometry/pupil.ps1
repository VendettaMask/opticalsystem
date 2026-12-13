param([string]$Dll=(Join-Path $PSScriptRoot 'bin/footprint/OpticalSystemDesign.Core.dll'),[string]$Tag='before')
$ErrorActionPreference='Stop'
$root=(Resolve-Path "$PSScriptRoot/../../../../..").Path
$loaded=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $Dll)))
if($loaded.ManifestModule.ModuleVersionId -ne [OpticalSystemDesign.Core.Optic].Assembly.ManifestModule.ModuleVersionId){throw 'Restart PowerShell for each assembly.'}
$reader=[OpticalSystemDesign.Core.FileIO.ZemaxZmxImporter]::new()
$rows=Get-Content "$PSScriptRoot/huygens-inputs.json" -Raw|ConvertFrom-Json -AsHashtable
$requests=Get-Content "$root/artifacts/validation/accuracy-20261212/study/rows.json" -Raw|ConvertFrom-Json -AsHashtable
$out=[ordered]@{assembly=(Get-FileHash $Dll).Hash}
foreach($item in $rows.sources.Keys){
    $r=$requests[[int]$item-1]
    if($r.key -ne 'Huygens PSF'){continue}
    $file=Join-Path $root "src/OpticalSystemDesign.App/Assets/SequentialExamples/$($r.lens)"
    if((Get-FileHash $file).Hash -ne $rows.sources[$item].source){throw "Mismatch $item"}
    $optic=$reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult().Configurations[$r.configuration-1]
    $v=(Get-Content "$root/artifacts/validation/accuracy-20261212/study/analyses/$('{0:D4}' -f [int]$item)/data.json" -Raw | ConvertFrom-Json -AsHashtable)['values']
    $wave=$optic.Wavelengths[$v.WavelengthNumber-1].Micrometers
    $marginal=$optic.Paraxial.MarginalRay($wave)
    $entry=[ordered]@{lens=$r.lens;wave=$wave;pd=$optic.Paraxial.EstimateExitPupilDiameter($wave);z=$optic.Paraxial.EstimateExitPupilLocation($wave);height=$marginal.Heights[-1][0];slope=$marginal.Slopes[-1][0]}
    $entry.shift=$entry.z*$entry.slope
    $entry.direct=2*($entry.height+$entry.shift)
    $stop=($optic.SurfaceGroup.Items | Where-Object IsStop| Select-Object -First 1).Number
    if($null -ne $stop -and $stop -gt 0){
        try{
            $m=$optic.Paraxial.GetTransferMatrix($stop,$optic.SurfaceGroup.Items.Count-1,$wave*1000)
            if($m.D -ne 0){$entry.invariant=2*$marginal.Heights[$stop][0]*$m.InputIndex/$m.OutputIndex/$m.D}
        }catch [System.NotSupportedException]{}
    }
    if([Math]::Abs($entry.direct) -lt 2*[Math]::ScaleB(1,-26)*([Math]::Abs($entry.height)+[Math]::Abs($entry.shift))){
        $entry.material=@(foreach($s in $optic.SurfaceGroup.Items){$s.MaterialAfter.RefractiveIndex($wave*1000)})
        $entry.thickness=@($optic.SurfaceGroup.Items.Thickness)
        $entry.radius=@($optic.SurfaceGroup.Items.Radius)
        $entry.h0=$marginal.Heights[1][0]
        $entry.stop=$stop
    }
    $out[$item]=$entry
}
$out|ConvertTo-Json -Depth 7 |Set-Content "$PSScriptRoot/pupil-$Tag.json"

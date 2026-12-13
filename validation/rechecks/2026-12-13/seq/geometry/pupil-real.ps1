param([string]$Dll=(Join-Path $PSScriptRoot 'bin/pupil/OpticalSystemDesign.Core.dll'))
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
    if(![double]::IsInfinity($optic.SurfaceGroup.Items[0].Thickness)){continue}
    $wave=@($optic.Wavelengths | Where-Object IsPrimary)[0].Micrometers
    $tracer=$optic.SequentialRayTracer
    $generator=$tracer.RayGenerator
    $launch=$generator.GetType().GetMethod('GenerateAtPhysicalField',[Reflection.BindingFlags]'NonPublic,Instance')
    $frame=$optic.SurfaceGroup.Items[-1].CoordinateSystem
    $entry=[ordered]@{lens=$r.lens;wave=$wave;pd=$optic.Paraxial.EstimateExitPupilDiameter($wave);z=$optic.Paraxial.EstimateExitPupilLocation($wave);aim=$optic.RayAimingEnabled;field=[string]$optic.FieldDefinition}
    function Invoke-MeridianProbe([double]$field,[double]$py){
        $bundle=$launch.Invoke($generator,@([double]0,$field,[double]0,$py,[double]$wave,[bool]$optic.RayAimingEnabled,$null,$false))
        $hit=$tracer.TraceFinalSamples($bundle)[0]
        if(!$hit -or $hit.Vignetted){throw 'clipped'}
        $d=$frame.ToLocalDirection($hit.Direction)
        if([math]::Abs($d.Z) -le 1e-12){throw 'parallel'}
        return [ordered]@{h=$frame.ToLocalPoint($hit.Position).Y;u=$d.Y/$d.Z}
    }
    try {
        $a=Invoke-MeridianProbe 1e-4 0
        $b=Invoke-MeridianProbe -1e-4 0
        $e=Invoke-MeridianProbe 5e-5 0
        $f=Invoke-MeridianProbe -5e-5 0
        $u=Invoke-MeridianProbe 2.5e-5 0
        $v=Invoke-MeridianProbe -2.5e-5 0
        $c=Invoke-MeridianProbe 0 .001
        $dprobe=Invoke-MeridianProbe 0 -.001
        if([math]::Abs($a.u-$b.u) -le 1e-15){throw 'infinite'}
        $z=-($a.h-$b.h)/($a.u-$b.u)
        $entry.probeZ=$z
        $entry.probeD=(($c.h-$dprobe.h)+$z*($c.u-$dprobe.u))/.001
        $entry.halfRatio=($e.u-$f.u)/($a.u-$b.u)
        $entry.quarterRatio=($u.u-$v.u)/($e.u-$f.u)
        $entry.rays=@($a,$b,$e,$f,$u,$v,$c,$dprobe)
    } catch {$entry.error=$_.Exception.Message}
    $out[$item]=$entry
}
$out|ConvertTo-Json -Depth 8 | Set-Content "$PSScriptRoot/pupil-real.json"

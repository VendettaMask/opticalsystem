param([int]$cycles=1,[string]$only='.',[string]$suffix='')
$ErrorActionPreference="Stop"
$repo=(Resolve-Path "$PSScriptRoot/../..").Path
$bin="$repo/tests/OpticalSystemDesign.Tests/bin/Release/net10.0"
$file="$repo/src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx"
foreach($name in 'OpticalSystemDesign.Core','OpticalSystemDesign.Application'){
 $lib=Join-Path $bin "$name.dll"
 if((Get-FileHash $lib).Hash -ne (Get-FileHash "$repo/src/OpticalSystemDesign.App/bin/Release/net10.0/$name.dll").Hash){throw 'Release dependency mismatch'}
 $null=[Reflection.Assembly]::LoadFrom($lib)
}
$app=[OpticalSystemDesign.Application.Services.WorkbenchApplication]::Create("blank","$bin/NoUserCatalogs","$bin/LensLibrary")
$token=[Threading.CancellationToken]::None
try{
 $app.Documents.OpenAsync($file,$token).GetAwaiter().GetResult()|Out-Null
 $rows=$app.Tolerancing.GetImportedOperands()
 $valid=$app.Tolerancing.ValidateOperands($rows)
 if(!$valid.IsValid -or $rows.Count -ne 50){throw "invalid $($valid.Messages)"}
 $o=([OpticalSystemDesign.Core.FileIO.ZemaxZmxImporter]::new()).Import([IO.File]::ReadAllText($file))
 $rt=[OpticalSystemDesign.Application.Runtime.WorkbenchRuntime]::new($o,$null,$null)
 $o=$rt.CurrentOptic
 $flags=[Reflection.BindingFlags]"Instance,NonPublic"
 $method=$rt.GetType().GetMethod("BuildConfiguredTolerancingWorker",$flags)
 $effective=[OpticalSystemDesign.Application.Contracts.ToleranceOperandDto[]]@($rows|Where-Object {($_.Kind -eq 'Compensator' -and $cycles -gt 0) -or ($_.Kind -notin 'TestWavelength','Compensator' -and "$($_.Index)" -match $only)})
 $study=$method.Invoke($rt,@($o,$effective,[OpticalSystemDesign.Application.Contracts.ToleranceCriterion]::RmsSpotRadius,$null,[OpticalSystemDesign.Application.Contracts.ToleranceCompensationAlgorithm]::DampedLeastSquares,$null,$null))
 $sa=[OpticalSystemDesign.Core.Tolerancing.SensitivityAnalysis]::new($o,$study)
 $old=$o.SurfaceGroup.Items[1]
 $nom=$sa.EvaluateNominal($cycles,$token)
 $live=$o.SurfaceGroup.Items[1]
 $p=$study.Perturbations[9]
 "id12=$($p.Name) oldX=$($old.CoordinateSystem.Origin.X) liveX=$($live.CoordinateSystem.Origin.X) same=$([object]::ReferenceEquals($old,$live))"
 $p.ApplyMaximum($o)
 "applied: oldX=$($old.CoordinateSystem.Origin.X) liveX=$($live.CoordinateSystem.Origin.X)"
 $p.Revert($o)
 foreach($s in $o.SurfaceGroup.Items){"S$($s.Number) radius=$($s.Geometry.Radius) sd=$($s.SemiDiameter) aperture=$($s.PhysicalAperture.Radius) mat=$($s.MaterialAfter.GetType().Name)"}
}finally{$app.Dispose()}

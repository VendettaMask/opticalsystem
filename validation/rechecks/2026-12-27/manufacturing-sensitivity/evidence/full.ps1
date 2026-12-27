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
 $def=[OpticalSystemDesign.Core.Optimization.MeritFunctionCatalog]::CreateDefaultRmsSpot($o)
 $dt=[OpticalSystemDesign.Core.Optimization.MeritFunctionCatalog]
 $all=[Reflection.BindingFlags]'NonPublic,Static'
 $getSamples=$dt.GetMethod('CreateWizardPupilSamples',$all)
 $metric=$rt.GetType().GetMethod("EvaluateToleranceCriterionCore",$all)
 $defs=[OpticalSystemDesign.Core.Optimization.MeritOperandDefinition[]]@(foreach($grp in $def|Where-Object {$_.Enabled -and $_.Weight -gt 0}|Group-Object Field,Wavelength,Type){
 $proto=$grp.Group[0].PSObject.BaseObject
 $wt=($grp.Group|Measure-Object -Property Weight -Sum).Sum
 $proto.PupilArms=6
 foreach($s in $getSamples.Invoke($null,@($proto,37))){
 $new=$proto.Clone(); $new.Px=$s.X; $new.Py=$s.Y; $new.Weight=$wt*$s.Weight
 $new
 }
 })
 "full pupil definitions=$($defs.Length)"
 $full=$o.CreateTolerancing()
 foreach($df in $defs){$full.AddOperand([OpticalSystemDesign.Core.Optimization.MeritFunctionCatalog]::CreateOperand($o,$df))}
 $full.SetCriterionEvaluator([Func[double]]{$metric.Invoke($null,@($o,$defs))})
 $full.AddCompensator($study.Compensators[0],1)
 $sa=[OpticalSystemDesign.Core.Tolerancing.SensitivityAnalysis]::new($o,$full)
 $run=$sa.GetType().GetMethod("EvaluateEndpoint",$flags)
 foreach($ci in @(0,1)){
 $nom=$sa.EvaluateNominal($ci,$token)
 "nom $ci = $($nom.Criterion)"
 $lines=foreach($row in $effective |Where-Object {$_.Index -ge 12 -and $_.Index -le 44}){
 foreach($useMax in @($false,$true)){
 $slice=[OpticalSystemDesign.Application.Contracts.ToleranceOperandDto[]]@($effective[0],$row)
 $study=$method.Invoke($rt,@($o,$slice,[OpticalSystemDesign.Application.Contracts.ToleranceCriterion]::RmsSpotRadius,$null,[OpticalSystemDesign.Application.Contracts.ToleranceCompensationAlgorithm]::DampedLeastSquares,$null,$null))
 $pert=$study.Perturbations[0]
 $v=$run.Invoke($sa,@($pert,$useMax,$ci,$token))
 [pscustomobject]@{id=$row.Index;side=if($useMax){'plus'}else{'minus'};delta_um=($v.Criterion-$nom.Criterion)*1000;nominal_mm=$nom.Criterion}
 }}
 $lines|Export-Csv "$PSScriptRoot/full$ci.csv" -Encoding utf8
 $lines|Where-Object id -in 12,30,42|Format-Table
 }
}finally{$app.Dispose()}

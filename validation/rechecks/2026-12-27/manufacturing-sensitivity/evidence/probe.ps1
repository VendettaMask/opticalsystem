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
 $nom=$sa.EvaluateNominal($cycles,$token)
 $map=@{}; $index=0
 $errs=@($effective|Where-Object Kind -ne Compensator)
 foreach($p in $study.Perturbations){if($map.ContainsKey($p.Name)){throw "duplicate $($p.Name)"};$map[$p.Name]=$errs[$index++].Index}
 "nominal=$($nom.Criterion) RMS mm cycles=$cycles count=$($map.Count)"; $nom.Compensators|Format-List
 $nom|ConvertTo-Json -Depth 7|Set-Content "$PSScriptRoot/local$cycles$suffix-nominal.json"
 $run=$sa.GetType().GetMethod("EvaluateEndpoint",$flags)
 $lines=foreach($row in $errs |Where-Object {($_.Index -ge 12 -and $_.Index -le 39) -or $_.Index -ge 45}){
 if($row.Index -ge 45){
 $row.GetType().GetProperty("Minimum").SetValue($row,-1.0e-9)
 $row.GetType().GetProperty("Maximum").SetValue($row,1.0e-9)
 }
 foreach($useMax in @($false,$true)){
 $slice=[OpticalSystemDesign.Application.Contracts.ToleranceOperandDto[]]@($effective[0],$row)
 $study=$method.Invoke($rt,@($o,$slice,[OpticalSystemDesign.Application.Contracts.ToleranceCriterion]::RmsSpotRadius,$null,[OpticalSystemDesign.Application.Contracts.ToleranceCompensationAlgorithm]::DampedLeastSquares,$null,$null))
 $sa=[OpticalSystemDesign.Core.Tolerancing.SensitivityAnalysis]::new($o,$study)
 $pert=$study.Perturbations[0]
 $v=$run.Invoke($sa,@($pert,$useMax,$cycles,$token))
 [pscustomobject]@{id=$row.Index;side=if($useMax){'plus'}else{'minus'};delta_um=($v.Criterion-$nom.Criterion)*1000;limit=$row.Maximum}
 }}
 $lines|Export-Csv "$PSScriptRoot/fresh.csv" -Encoding utf8
 $lines|Select-Object -Last 16|Format-Table
}finally{$app.Dispose()}

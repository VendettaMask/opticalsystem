param([int]$cycles=1,[string]$only='.',[string]$suffix='')
$ErrorActionPreference="Stop"
$repo=(Resolve-Path "$PSScriptRoot/../..").Path
$bin="$repo/src/OpticalSystemDesign.Application/bin/Release/net10.0"
$file="$repo/src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx"
foreach($name in 'OpticalSystemDesign.Core','OpticalSystemDesign.Application'){
 $lib=Join-Path $bin "$name.dll"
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
 if($suffix -eq '-tiny'){
    foreach($row in $effective|Where-Object Index -ge 45){
       $row.GetType().GetProperty("Minimum").SetValue($row,-1.0e-9)
       $row.GetType().GetProperty("Maximum").SetValue($row,1.0e-9)
    }
 }
 $study=$method.Invoke($rt,@($o,$effective,[OpticalSystemDesign.Application.Contracts.ToleranceCriterion]::RmsSpotRadius,$null,[OpticalSystemDesign.Application.Contracts.ToleranceCompensationAlgorithm]::DampedLeastSquares,$null,$null))
 $sa=[OpticalSystemDesign.Core.Tolerancing.SensitivityAnalysis]::new($o,$study)
 $nom=$sa.EvaluateNominal($cycles,$token)
 $map=@{}; $index=0
 $errs=@($effective|Where-Object Kind -ne Compensator)
 foreach($p in $study.Perturbations){if($map.ContainsKey($p.Name)){throw "duplicate $($p.Name)"};$map[$p.Name]=$errs[$index++].Index}
 "nominal=$($nom.Criterion) RMS mm cycles=$cycles count=$($map.Count)"; $nom.Compensators|Format-List
 $nom|ConvertTo-Json -Depth 7|Set-Content "$PSScriptRoot/local$cycles$suffix-nominal.json"
 $sw=[Diagnostics.Stopwatch]::StartNew()
 $results=$sa.Run($cycles,$token)
 $lines=foreach($r in $results){[pscustomobject]@{
 id=$map[$r.Perturbation];label=$r.Perturbation;nominal_mm=$nom.Criterion;minus_mm=$r.NegativeCriterion;plus_mm=$r.PositiveCriterion;worst_mm=$r.WorstCriterion;delta_mm=$r.DeltaCriterion;
 focus_nom_mm=$nom.Compensators.Value;focus_minus_mm=$r.NegativeEvaluation.Compensators.Value;focus_plus_mm=$r.PositiveEvaluation.Compensators.Value}}
 $lines|Sort-Object id|Export-Csv "$PSScriptRoot/local$cycles$suffix.csv" -Encoding utf8
 $lines|Select-Object -First 3|Format-Table
 "rows=$($lines.Count) time=$($sw.Elapsed.TotalSeconds)"
}finally{$app.Dispose()}

param([int]$n=100,[int]$seed=1234,[int]$workers=12,[string]$tag='first',[string]$variant='all',[int]$cycles=1,[double]$limit=0.05)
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
 "imported n=$($rows.Count)"; $rows|Group-Object Distribution|Format-Table Name,Count
 $rows|Select-Object Index,Kind,SurfaceNumber,EndSurfaceNumber,Minimum,Maximum,Distribution,MinimumZernikeTerm,MaximumZernikeTerm|Export-Csv "$PSScriptRoot/rows-$tag.csv"
 $rows=[OpticalSystemDesign.Application.Contracts.ToleranceOperandDto[]]@($rows|Where-Object {
  if($_.Index -eq 1){$cycles -gt 0}
  elseif($_.Index -eq 2){$true}
  elseif($variant -eq "all"){$true}
  elseif($variant -eq 'noform'){$_.Index -notin (40..44)}
  elseif($variant -eq 'form'){$_.Index -in (40..44)}
  else{"$($_.Index)" -match $variant}
 })
 $ctor=[OpticalSystemDesign.Application.Contracts.TolerancingRequestDto].GetConstructors()|Sort-Object {$_.GetParameters().Length} -Descending|Select-Object -First 1
 $par=$ctor.GetParameters()
 $vals=[object[]]::new($par.Length)
 for($i=0;$i -lt $par.Length;$i++){$vals[$i]=$par[$i].DefaultValue; if($par[$i].Name -eq 'MaxDegreeOfParallelism'){$vals[$i]=[int]$workers}}
 $vals[0]=1;$vals[1]=0.0;$vals[2]=0.0;$vals[3]=$n;$vals[4]=$seed;$vals[5]=$cycles;$vals[6]=$rows;$vals[8]=$limit
 for($i=0;$i -lt $par.Length;$i++){if($par[$i].Name -eq 'Mode'){$vals[$i]=[OpticalSystemDesign.Application.Contracts.ToleranceAnalysisMode]::SkipSensitivity}}
 $sw=[Diagnostics.Stopwatch]::StartNew()
 "trials=$n seed=$seed workers=$workers variant=$variant cycles=$cycles limit=$limit started=$([datetime]::Now.ToString('s'))"
 $study=$ctor.Invoke($vals)
 $revision=$app.Events.Revision
 $v=$app.Tolerancing.ValidateStudy($study)
 if(!$v.IsValid){throw "public validation failed $($v.Messages)"}
 $result=$app.Tolerancing.RunAsync($study,$token).GetAwaiter().GetResult()
 if($revision -ne $app.Events.Revision -or $result.TrialRows.Count -ne $n){throw "count or revision $($result.Summary)"}
 $result.Statistics|Format-List
 $result.Statistics|ConvertTo-Json|Set-Content "$PSScriptRoot/stats-$tag.json"
 $result.TrialRows |Select-Object Trial,Merit,CompensatedMerit,CriterionValue,Degradation,Passed,AcceptanceMargin,@{n='gap_mm';e={$_.Compensators[0].Value}}|Export-Csv "$PSScriptRoot/mc-$tag.csv" -Encoding utf8
 "seconds=$($sw.Elapsed.TotalSeconds)"
}finally{$app.Dispose()}

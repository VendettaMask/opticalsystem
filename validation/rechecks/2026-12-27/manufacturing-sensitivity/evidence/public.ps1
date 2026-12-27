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
 $ctor=[OpticalSystemDesign.Application.Contracts.TolerancingRequestDto].GetConstructors()|Sort-Object {$_.GetParameters().Length} -Descending|Select-Object -First 1
 $par=$ctor.GetParameters()
 $vals=[object[]]::new($par.Length)
 for($i=0;$i -lt $par.Length;$i++){$vals[$i]=$par[$i].DefaultValue; if($par[$i].Name -eq 'MaxDegreeOfParallelism'){$vals[$i]=[int]2}}
 $vals[0]=1;$vals[1]=0.0;$vals[2]=0.0;$vals[3]=0;$vals[4]=1234;$vals[5]=1;$vals[6]=$rows
 $study=$ctor.Invoke($vals)
 $revision=$app.Events.Revision
 if(!$app.Tolerancing.ValidateStudy($study).IsValid){throw "public validation failed"}
 $result=$app.Tolerancing.RunAsync($study,$token).GetAwaiter().GetResult()
 if($revision -ne $app.Events.Revision -or $result.SensitivityRows.Count -ne 48){throw "public count or revision"}
 $result.SensitivityRows|ConvertTo-Json -Depth 10|Set-Content "$PSScriptRoot/public.json"
 $result.SensitivityRows[0]|Format-List
}finally{$app.Dispose()}

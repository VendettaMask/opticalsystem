param([int]$Workers = 12, [switch]$IncludeIndependent)
$ErrorActionPreference = 'Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$previous=(Resolve-Path (Join-Path $PSScriptRoot '../manufacturing-monte-carlo')).Path
$job=Join-Path $repo ('artifacts/mc-recheck-' + [guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $job
$example=Join-Path $repo 'src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx'
if((Get-FileHash -LiteralPath $example).Hash -ne 'B08F276F4BE00FB0D578D3DF88FEECE2A0897E34B1F62169CB2C4DEC7DE0B40E'){throw "Example identity changed."}
Write-Output $job
Expand-Archive -LiteralPath "$previous/evidence/replay-files.zip" -DestinationPath "$job/reference"
Expand-Archive -LiteralPath "$PSScriptRoot/inputs-5-128.zip" -DestinationPath "$job/3-5-128"
foreach($file in 'Replay.cs','Replay.csproj','MC.ps1','Endpoints.ps1','Compare.mjs'){
 Copy-Item -LiteralPath (Join-Path $PSScriptRoot $file) -Destination $job
}
dotnet build "$job/Replay.csproj" -c Release --nologo
if($LASTEXITCODE){throw 'Replay build failed'}
foreach($case in 1,5) {
 $n=if($case -eq 1){2000}else{128}
 $source=if($case -eq 1){"$job/reference/3-1-2000"}else{"$job/3-5-128"}
 dotnet "$job/bin/Release/net10.0/Replay.dll" $job $source $case $n $Workers
 if($LASTEXITCODE){throw "Replay failed for $n trials"}
}
& "$job/Endpoints.ps1" -cycles 1
if($IncludeIndependent){& "$job/MC.ps1" -n 2000 -seed 20261227 -workers $Workers -tag public}
node "$job/Compare.mjs" $job $previous "$job/reference" "$repo/tests/OpticalSystemDesign.Tests/Fixtures/manufacturing-sensitivity"
if($LASTEXITCODE){throw 'Comparison failed'}
$result=Get-Content "$job/summary.json" -Raw |ConvertFrom-Json
if($result.main.match -ne 2000 -or $result.main.native.pass -ne 1942 -or $result.main.product.pass -ne 1942){throw 'Yield regression at 50 um'}
if($result.endpoints.below1e4 -ne 96){throw 'Sensitivity regression'}
foreach($row in (Import-Csv "$job/replay-1-2000.csv")){
 foreach($t in 15,20,25,30,35,40,45,50,55,60,65,70,80,90,100){
   if(([double]$row.Zemax_um -le $t) -ne ([double]$row.Release_um -le $t)){throw "Trial $($row.Trial) disagrees at $t um"}
 }
}
Write-Output "Passed 2,000 matched trials at 15 limits and all 96 sensitivity endpoints. Review numerical differences in $job/summary.json."

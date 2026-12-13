param([ValidateSet('prepare','before','after')][string]$Stage='prepare')
$ErrorActionPreference='Stop'
$base=Split-Path $PSScriptRoot
$repo=(Resolve-Path "$base/../../../..").Path
$env:TEMP=(New-Item "$PSScriptRoot/bin/tmp" -ItemType Directory -Force).FullName
$env:TMP=$env:TEMP
$env:DOTNET_PROCESSOR_COUNT=5
$env:LED_ASSETS="$repo/src/OpticalSystemDesign.App"
$hashes=@{
  before='AF2213245AC2A172B6E7DE93FACCF5F378A316F4128C0EB56CAE8D825807393A'
  after='C163EF88770F9EC44912F55BDA601BD2FE3E1F9553F1B9EA34848B25609CDB1B'
}
$locations=@{
  before="$repo/obj/grin-prism-20261213/bin/OpticalSystemDesign.Tests/release"
  after="$base/isolated/bin/OpticalSystemDesign.Core/release"
}
$core='OpticalSystemDesign.Core.dll'
if($Stage -eq 'prepare'){
  foreach($key in $hashes.Keys){
    if((Get-FileHash "$($locations[$key])/$core").Hash -ne $hashes[$key]){throw "Unexpected $key version"}
  }
  $out=(New-Item "$PSScriptRoot/bin/harness" -ItemType Directory -Force).FullName
  $program=Get-Content "$base/full/Program.cs" -Raw
  $adjust=$program.Replace('Path.GetFullPath("../../../../src/OpticalSystemDesign.App")','Path.GetFullPath(Environment.GetEnvironmentVariable("LED_ASSETS")!)')
  if($program -eq $adjust){throw 'Missing asset path'}
  Set-Content -LiteralPath "$out/Program.cs" -Value $adjust -Encoding utf8
  $csproj=(Get-Content "$base/full/Full.csproj" -Raw).Replace('../isolated/',"$base/isolated/")
  Set-Content -LiteralPath "$out/Full.csproj" -Value $csproj -Encoding utf8
  dotnet build "$out/Full.csproj" -c Release -m:1 -nr:false -p:UseSharedCompilation=false -p:NuGetAudit=false --nologo
  if($LASTEXITCODE){throw 'Build failed'}
  foreach($key in $hashes.Keys){
    $run=(New-Item "$PSScriptRoot/bin/$key" -ItemType Directory -Force).FullName
    Copy-Item "$out/bin/Release/net10.0/*" -Destination $run
    Copy-Item "$($locations[$key])/$core" -Destination $run -Force
  }
  return
}
$run="$PSScriptRoot/bin/$Stage"
if((Get-FileHash "$run/$core").Hash -ne $hashes[$Stage]){throw 'Assembly mismatch'}
Push-Location $run
try{
  dotnet .\Full.dll fixed edited | Tee-Object "$PSScriptRoot/$Stage.log"
  if($LASTEXITCODE){throw 'Trace failed'}
}finally{Pop-Location}

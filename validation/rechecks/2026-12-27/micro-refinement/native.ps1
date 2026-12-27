#requires -Version 7
param([Parameter(Mandatory)][string]$S4,
      [ValidateSet(17,19,21,23,25)][int[]]$Orders = @(17,19,21))
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path $S4).Path
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/refine-native-$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($work)
$inputPath = Join-Path $work 'native.lua'
$template = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../../2026-12-20/s4-meep-source/inputs/s4-low.lua')
if (!$template.Contains('{5,9}')) {throw 'Unexpected reference control'}
$template.Replace('{5,9}', '{' + ($Orders -join ',') + '}') | Set-Content -LiteralPath $inputPath -Encoding ascii
$env:OPENBLAS_NUM_THREADS = 4
$env:OMP_NUM_THREADS = 1
'order,nm,pT,pR,sT,sR'
& $exe $inputPath
if ($LASTEXITCODE) { throw "Original S4 failed ($LASTEXITCODE)" }

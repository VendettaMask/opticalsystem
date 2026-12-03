$ErrorActionPreference='Stop'
$repoRoot=Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
Set-Location -LiteralPath $repoRoot
. ./scripts/lib/local-desktop.ps1
$paths=Get-LocalDesktopPaths $repoRoot
Invoke-WithLocalDesktopLock $paths.Lock {
    $handles=[Collections.Generic.List[IO.FileStream]]::new()
    try {
        $receipt=Assert-LocalDesktopReceipt $paths;$inputs=Get-LocalDesktopInputs $paths
        if($inputs.Sha256 -ne $receipt.Inputs.Sha256){throw 'Stale source before test.'}
        foreach($file in Get-ChildItem -LiteralPath $paths.Output -Recurse -File){
            if($file.Extension -ne '.pdb'){$handles.Add([IO.File]::Open($file.FullName,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read))}
        }
        & dotnet build tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-restore -m:1 -nr:false -p:BuildProjectReferences=false -v:minimal *> (Join-Path $PSScriptRoot 'test-build-final.log')
        if($LASTEXITCODE -ne 0){throw 'Test build failed.'}
        $identities=[ordered]@{}
        foreach($p in @('Core','Application','App')){
            $file="OpticalSystemDesign.$p.dll";$target=Join-Path $repoRoot "tests/OpticalSystemDesign.Tests/bin/Release/net10.0/$file"
            $handles.Add([IO.File]::Open($target,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read))
            $product=(Get-FileHash -LiteralPath "src/OpticalSystemDesign.$p/bin/Release/net10.0/$file").Hash.ToLowerInvariant()
            $test=(Get-FileHash -LiteralPath $target).Hash.ToLowerInvariant()
            if($product -ne $test){throw "Preflight binary mismatch: $p"}
            $identities[$file]=[ordered]@{ProductSha256=$product;TestSha256=$test;Equal=$true}
        }
        $handles.Add([IO.File]::Open((Join-Path $repoRoot 'tests/OpticalSystemDesign.Tests/bin/Release/net10.0/OpticalSystemDesign.Tests.dll'),[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::Read))
        $env:OPTICAL_NSC_PICTURE_EVIDENCE=Join-Path $repoRoot 'validation/rechecks/2026-12-03/nsc-trace-picture'
        $filter=(Get-Content -LiteralPath (Join-Path $PSScriptRoot 'final-filter.txt') -Raw).Trim()
        $env:VSTEST_CONNECTION_TIMEOUT="180"
        $previousPreference=$ErrorActionPreference
        $ErrorActionPreference="Continue"
        try {
        & dotnet test tests/OpticalSystemDesign.Tests/OpticalSystemDesign.Tests.csproj -c Release --no-build --no-restore --filter $filter --logger 'trx;LogFileName=picture-final.trx' --results-directory tmp/nsc-trace-picture-20261203 *> (Join-Path $PSScriptRoot 'picture-final.log')
        $testExit=$LASTEXITCODE
        } finally { $ErrorActionPreference=$previousPreference }
        $identities|ConvertTo-Json -Depth 5|Set-Content -LiteralPath (Join-Path $PSScriptRoot 'binary-identities.json') -Encoding utf8
        $receipt=Assert-LocalDesktopReceipt $paths
        $after=Get-LocalDesktopInputs $paths
        [pscustomobject]@{Action='ScopedVerify';Method='Normal build lock and read-only product/test payload handles';
            RepositoryRoot=$repoRoot;BuiltUtc=$receipt.BuiltUtc;Samples=$receipt.Samples;Windows=$receipt.Windows;
            InputsSha256=$inputs.Sha256;AfterInputsSha256=$after.Sha256;SourcesUnchanged=($after.Sha256 -eq $inputs.Sha256);TestExit=$testExit}|
            ConvertTo-Json|Set-Content -LiteralPath (Join-Path $PSScriptRoot 'release-verify-final.json') -Encoding utf8
        if($testExit -ne 0){throw 'Scoped regression failed.'}
        if($after.Sha256 -ne $inputs.Sha256){throw 'Concurrent source change after frozen validation.'}
        Write-Output 'Frozen scoped verification passed.'
    } finally {foreach($handle in $handles){$handle.Dispose()}}
}



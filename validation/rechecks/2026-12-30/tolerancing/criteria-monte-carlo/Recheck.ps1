param([string[]]$Cases, [ValidateRange(1,16)][int]$Workers=4)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../../..')).Path
$job = Join-Path $repo ('artifacts/tolerance-mtf-mc-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $job
$bin = Join-Path $repo 'src/OpticalSystemDesign.App/bin/Release/net10.0'
$source = Join-Path $repo 'src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj'
dotnet build $source -c Release --no-restore -m:1 -nr:false -p:UseSharedCompilation=false
if ($LASTEXITCODE) { throw 'Release build failed' }
Copy-Item -LiteralPath "$PSScriptRoot/Replay.csproj","$PSScriptRoot/Replay.cs" -Destination $job
dotnet build "$job/Replay.csproj" -p:BinRoot="$bin" -c Release -p:UseSharedCompilation=false
if ($LASTEXITCODE) { throw 'Replay build failed' }
$runner = Join-Path $job 'bin/Release/net10.0'
foreach ($module in 'Core','Application') {
    $dll = "OpticalSystemDesign.$module.dll"
    if ((Get-FileHash -LiteralPath "$runner/$dll").Hash -ne (Get-FileHash -LiteralPath "$bin/$dll").Hash) {
        throw "Mismatched $dll, rebuild before comparison."
    }
}
$checks = @(Import-Csv "$PSScriptRoot/summary.csv")
if (!$Cases) { $Cases = $checks.case }
Expand-Archive -LiteralPath "$PSScriptRoot/inputs.zip" -DestinationPath "$job/native"
foreach ($case in $Cases) {
    $expected = $checks | Where-Object case -CEQ $case
    if (!$expected) { throw "Unknown case $case" }
    $spec = $case.Split('-')
    dotnet "$runner/Replay.dll" $job "$job/native/$case" $spec[1] $spec[2] $Workers $repo
    if ($LASTEXITCODE) { throw "$case failed" }
    $rows = @(Import-Csv "$job/$case.csv")
    if ($rows.Count -ne [int]$expected.trials) { throw "Incomplete $case" }
    $n = 0
    foreach ($row in $rows) {
        if (![double]::IsFinite($row.error) -or ![double]::IsFinite($row.at_native_gap_error) -or
            [Math]::Abs([double]$row.at_native_gap_error) -gt [double]$expected.max_same_gap_error + 1e-9 -or
            [Math]::Abs([double]$row.error) -gt [double]$expected.max_error + 1e-9) {
            throw "Regression in $case at sample $($row.trial)"
        }
        if ($row.native_pass -ne $row.local_pass) { $n++ }
    }
    if ($n -gt [int]$expected.changed_decisions) { throw "New yield discrepancy in $case" }
}
Write-Output "Results in $job"

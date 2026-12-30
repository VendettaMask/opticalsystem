param([string[]]$Cases, [switch]$IncludeMonteCarlo)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$job = Join-Path $repo ('artifacts/tolerance-criteria-' + [guid]::NewGuid().ToString('N'))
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
$summary = Import-Csv "$PSScriptRoot/summary.csv"
if (!$Cases) { $Cases = $summary.case }
foreach ($id in $Cases) {
    if ($id -cnotin $summary.case) { throw "Unknown case $id" }
}
dotnet "$runner/Replay.dll" $repo "$PSScriptRoot/native" "$job/comparison" 48 @Cases
if ($LASTEXITCODE) { throw 'Sensitivity run failed' }
foreach ($id in $Cases) {
    $reference = $summary | Where-Object case -CEQ $id
    $list = @(Import-Csv "$job/comparison/$id.csv")
    if ($list.Count -ne [int]$reference.rows) { throw "Incomplete comparison $id" }
    foreach ($row in $list) {
        foreach ($side in 'nominal','min','max') {
            $key = $side + '_error'
            $difference = [Math]::Abs([double]$row.$key)
            $bound = if ($side -eq 'nominal') { [double]$reference.max_abs_nominal_error } else { [double]$reference.max_abs_delta_error }
            if (![double]::IsFinite($difference) -or $difference -gt $bound + 1e-9) {
                throw "New regression in $id at item $($row.position), field $($row.field), $side"
            }
        }
    }
}
Write-Output "Results in $job/comparison. Check summary.csv and README.md for known deviations."
if ($IncludeMonteCarlo) {
    & "$PSScriptRoot/../../2026-12-27/manufacturing-monte-carlo-fixed/Recheck.ps1" -Workers 4 -IncludeIndependent
}

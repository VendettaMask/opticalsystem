$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../../..')).Path
$job = Join-Path $repo ('artifacts/tolerance-inverse-' + [guid]::NewGuid().ToString('N'))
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
dotnet "$runner/Replay.dll" $repo $PSScriptRoot $job
if ($LASTEXITCODE) { throw 'Inverse replay failed' }
foreach ($case in 'InverseLimit','InverseIncrement') {
    $rows = @(Import-Csv "$job/$case.csv")
    if ($rows.Count -ne 96) { throw "Incomplete $case" }
    foreach ($row in $rows) {
        $limit = if ($row.unit -eq 'deg') { 2e-6 } elseif ($row.unit -eq 'mm') { 5e-7 } else { 1e-8 }
        if (![double]::IsFinite($row.error) -or [Math]::Abs([double]$row.error) -gt $limit -or
            ![double]::IsFinite($row.error_um) -or [Math]::Abs([double]$row.error_um) -gt 1e-5) {
            throw "$case row $($row.number) $($row.endpoint) differs from reference"
        }
    }
}
Write-Output "Results in $job"

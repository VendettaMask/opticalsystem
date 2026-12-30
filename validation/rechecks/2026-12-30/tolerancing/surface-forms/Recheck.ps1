$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../../..')).Path
$job = Join-Path $repo ('artifacts/tolerance-forms-' + [guid]::NewGuid().ToString('N'))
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
dotnet "$runner/Replay.dll" $repo $PSScriptRoot "$job/comparison"
if ($LASTEXITCODE) { throw 'Surface form replay failed.' }
foreach ($analysis in 'samples','sensitivity') {
    $list = @(Import-Csv "$job/comparison/$analysis.csv")
    $keys = if ($analysis -eq 'samples') { @('error_um') } else { @('error_min_um','error_max_um') }
    $expected = if ($analysis -eq 'samples') { 360 } else { 59 }
    if ($list.Count -ne $expected) { throw "Missing rows in $analysis" }
    foreach ($row in $list) {
        foreach ($key in $keys) {
            $errorUm = [Math]::Abs([double]$row.$key)
            if (![double]::IsFinite($errorUm) -or $errorUm -gt 1e-6) { throw "$analysis $($row.case) $key $errorUm" }
        }
    }
}
Write-Output "Results in $job/comparison"

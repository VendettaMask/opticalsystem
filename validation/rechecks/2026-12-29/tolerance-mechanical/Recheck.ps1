$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$job = Join-Path $repo ('artifacts/mechanical-check-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $job
Write-Output $job
$example = Join-Path $repo 'src/OpticalSystemDesign.App/Assets/SequentialExamples/Manufacturing/Apochromatic_for_Cost_3_TDE_defaults.zmx'
if ((Get-FileHash -LiteralPath $example).Hash -ne 'B08F276F4BE00FB0D578D3DF88FEECE2A0897E34B1F62169CB2C4DEC7DE0B40E') { throw 'Manufacturing example changed' }
Copy-Item "$PSScriptRoot/../../2026-12-27/manufacturing-monte-carlo-fixed/Replay.csproj" $job
Copy-Item "$PSScriptRoot/Replay.cs" $job
dotnet build "$job/Replay.csproj" -c Release --nologo
if ($LASTEXITCODE) { throw 'Build failed' }
dotnet "$job/bin/Release/net10.0/Replay.dll" $repo $PSScriptRoot $job
if ($LASTEXITCODE) { throw 'Comparison failed' }

# Preserve the manufacturer's F/8 and MAZH solves while removing the image compensator.
$base = "$PSScriptRoot/../../2026-12-27"
Copy-Item "$base/manufacturing-monte-carlo-fixed/Endpoints.ps1" $job
& "$job/Endpoints.ps1" -cycles 0 | Out-Null
$release = @(Import-Csv "$job/local0.csv")
$native = @(Import-Csv "$base/manufacturing-sensitivity-fixed/evidence/3-0/raw.csv")
if ($release.Count -ne 48 -or $native.Count -ne 48) { throw 'Expected all 48 tolerances.' }
$paired = for ($i = 0; $i -lt 48; $i++) {
    $n = $native[$i]
    $r = $release[$i]
    if ([int]$r.id -ne ($i + 3) -or [int]$n.position -ne $i -or !$r.label.StartsWith($n.type + ' ')) {
        throw "Unexpected tolerance at index $i"
    }
    $zn = [double]$n.nominal * 10000
    $zm = [double]$n.delta_min * 10000
    $zp = [double]$n.delta_max * 10000
    $lm = ([double]$r.minus_mm - [double]$r.nominal_mm) * 1000
    $lp = ([double]$r.plus_mm - [double]$r.nominal_mm) * 1000
    if (!([Math]::Abs($zn - [double]$r.nominal_mm * 1000) -lt 0.000001 -and
          [Math]::Abs($lm - $zm) -lt 0.0001 -and [Math]::Abs($lp - $zp) -lt 0.0001)) {
        throw "Uncompensated endpoint mismatch on row $($r.id)"
    }
    [pscustomobject]@{
        TDE = [int]$r.id
        Code = $n.type
        ZemaxMinus_um = $zm
        ReleaseMinus_um = $lm
        ErrorMinus_um = $lm - $zm
        ZemaxPlus_um = $zp
        ReleasePlus_um = $lp
        ErrorPlus_um = $lp - $zp
    }
}
$paired | Export-Csv "$job/uncompensated.csv" -Encoding utf8
$nativeRank = $paired | Sort-Object { [Math]::Max($_.ZemaxMinus_um, $_.ZemaxPlus_um) } -Descending
$releaseRank = $paired | Sort-Object { [Math]::Max($_.ReleaseMinus_um, $_.ReleasePlus_um) } -Descending
if (($nativeRank.TDE -join ',') -ne ($releaseRank.TDE -join ',')) { throw 'Review uncompensated sensitivity order.' }
Write-Output 'Uncompensated sensitivity passed for 48 rows, 96 endpoints and the full ranking.'

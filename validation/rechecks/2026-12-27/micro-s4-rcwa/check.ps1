#requires -Version 7.0
param(
    [string]$Managed = (Join-Path $PSScriptRoot 'managed.csv'),
    [string]$Native = (Join-Path $PSScriptRoot '../micro-s4-port/native.csv'),
    [ValidateSet(568,573,574)][int[]]$Wavelengths = @(568,573,574)
)
$ErrorActionPreference = 'Stop'
$ports = @(Import-Csv -LiteralPath $Managed)
$reference = Import-Csv -LiteralPath $Native
if (!$Wavelengths.Count -or $ports.Count -ne 8 * $Wavelengths.Count -or
    @($Wavelengths | Sort-Object -Unique).Count -ne $Wavelengths.Count) {
    throw 'Expected two bands of four calculations for each distinct wavelength'
}

function Get-FluxRow($rows, $method, $order, $wave) {
    $found = @($rows | Where-Object { $_.form -eq $method -and $_.order -eq $order -and $_.nm -eq $wave })
    if ($found.Count -ne 1) { throw "Missing or duplicate entry $method/$order/$wave" }
    foreach ($c in 'pT','pR','sT','sR') {
        if ([string]::IsNullOrWhiteSpace($found[0].$c) -or ![double]::IsFinite([double]$found[0].$c) -or [double]$found[0].$c -lt 0) {
            throw "Invalid $c for $method/$order/$wave"
        }
    }
    $found[0]
}
function Measure-FluxDifference($a, $b, $columns = @('pT','pR','sT','sR')) {
    # These three cases have one propagating order. All calculations use fractions.
    $d = foreach ($c in $columns) { [math]::Abs([double]$a.$c - [double]$b.$c) }
    ($d | Measure-Object -Maximum).Maximum
}
function Test-PassivePower($p) {
    ([double]$p.pT + [double]$p.pR -le 1.0000001) -and ([double]$p.sT + [double]$p.sR -le 1.0000001)
}
function Get-Review($rows) {
    $spread = foreach ($cols in @(@('pT','pR'), @('sT','sR'))) {
        $pairs = @((Measure-FluxDifference $rows[0] $rows[1] $cols),
                   (Measure-FluxDifference $rows[1] $rows[2] $cols),
                   (Measure-FluxDifference $rows[0] $rows[2] $cols))
        ($pairs | Measure-Object -Maximum).Maximum
    }
    $cross = Measure-FluxDifference $rows[2] $rows[3]
    $passive = @($rows | Where-Object { !(Test-PassivePower $_) }).Count -eq 0
    $change = [Math]::Max($spread[0], $spread[1])
    [pscustomobject]@{
        pSpread = $spread[0]; sSpread = $spread[1]; spread = $change; cross = $cross
        powerValid = $passive; accepted = $passive -and $change -le .01 -and $cross -le .01
    }
}
foreach ($nm in $Wavelengths) {
    $highest = if ($nm -eq 574) { 13 } else { 15 }
    foreach ($n in 9,$highest) {
        $band = @($ports | Where-Object { $_.highest -eq $n -and $_.nm -eq $nm })
        $measured = @(foreach ($order in ($n-4),($n-2),$n) { Get-FluxRow $band 'nv' $order $nm }
                      Get-FluxRow $band 'ref' $n $nm)
        $nativeRows = @($measured | ForEach-Object { Get-FluxRow $reference $_.form $_.order $nm })
        $review = Get-Review $measured
        $control = Get-Review $nativeRows
        $errors = for ($i=0; $i -lt 4; $i++) {
            $row = $measured[$i]
            foreach ($c in 'pSpread','sSpread','cross') {
                if ([string]::IsNullOrWhiteSpace($row.$c) -or ![double]::IsFinite([double]$row.$c) -or
                    [Math]::Abs([double]$row.$c - $review.$c) -gt 1e-14) { throw "Wrong $c at $nm/$n" }
            }
            if ([bool]::Parse($row.rawValid) -ne (Test-PassivePower $row) -or
                [bool]::Parse($row.powerValid) -ne $review.powerValid -or
                [bool]::Parse($row.accepted) -ne $review.accepted) { throw "Wrong decision at $nm/$n" }
            Measure-FluxDifference $row $nativeRows[$i]
        }
        [pscustomobject]@{
            nm = $nm
            highest = $n
            portMaxPP = ($errors | Measure-Object -Maximum).Maximum * 100
            nvTPercent = ([double]$measured[2].pT + [double]$measured[2].sT) * 50
            refTPercent = ([double]$measured[3].pT + [double]$measured[3].sT) * 50
            nativeSpreadPP = $control.spread * 100
            spreadPP = $review.spread * 100
            nativeCrossPP = $control.cross * 100
            crossPP = $review.cross * 100
            nativePowerValid = $control.powerValid
            powerValid = $review.powerValid
            nativeAccepted = $control.accepted
            accepted = $review.accepted
        }
    }
}

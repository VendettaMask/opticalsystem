#requires -Version 7.0
param(
    [string]$Managed = (Join-Path $PSScriptRoot 'managed.csv'),
    [string]$Native = (Join-Path $PSScriptRoot 'native.csv')
)
$ErrorActionPreference = 'Stop'
$ports = Import-Csv -LiteralPath $Managed
$reference = Import-Csv -LiteralPath $Native

function Get-FluxRow($rows, $method, $order, $wave) {
    $found = @($rows | Where-Object { $_.form -eq $method -and $_.order -eq $order -and $_.nm -eq $wave })
    if ($found.Count -ne 1) { throw "Missing or duplicate entry $method/$order/$wave" }
    foreach ($c in 'pT','pR','sT','sR') {
        if ([string]::IsNullOrEmpty($found[0].$c) -or ![double]::IsFinite([double]$found[0].$c)) {
            throw "Invalid $c for $method/$order/$wave"
        }
    }
    $found[0]
}
function Measure-FluxDifference($a, $b) {
    # These three cases have one propagating order. Return percentage points.
    $d = foreach ($c in 'pT','pR','sT','sR') { [math]::Abs([double]$a.$c - [double]$b.$c) * 100 }
    ($d | Measure-Object -Maximum).Maximum
}
function Test-PassivePower($p) {
    ([double]$p.pT + [double]$p.pR -le 1.0000001) -and ([double]$p.sT + [double]$p.sR -le 1.0000001)
}
foreach ($nm in 568,573,574) {
    $n = if ($nm -eq 574) { 13 } else { 15 }
    $errors = foreach ($order in 5,9,$n) {
        foreach ($method in 'ref','nv') {
            $before = Get-FluxRow $reference $method $order $nm
            $after = Get-FluxRow $ports $method $order $nm
            Measure-FluxDifference $before $after
        }
    }
    $direct = Get-FluxRow $reference 'ref' $n $nm
    $high = Get-FluxRow $reference 'nv' $n $nm
    $mid = Get-FluxRow $reference 'nv' ($n-2) $nm
    $low = Get-FluxRow $reference 'nv' ($n-4) $nm
    $power = (Test-PassivePower $low) -and (Test-PassivePower $mid) -and
             (Test-PassivePower $high) -and (Test-PassivePower $direct)
    $change = @((Measure-FluxDifference $low $mid), (Measure-FluxDifference $mid $high),
                (Measure-FluxDifference $low $high)) | Measure-Object -Maximum
    $cross = Measure-FluxDifference $direct $high
    $matched = ($errors | Measure-Object -Maximum).Maximum
    $managedCross = Measure-FluxDifference (Get-FluxRow $ports 'ref' $n $nm) (Get-FluxRow $ports 'nv' $n $nm)
    [pscustomobject]@{
        nm = $nm
        order = $n
        portMaxPP = $matched
        nativeOrderSpreadPP = $change.Maximum
        nativeCrossPP = $cross
        managedCrossPP = $managedCross
        nativePowerValid = $power
        nativeAccepted = $power -and $change.Maximum -le 1 -and $cross -le 1
    }
}

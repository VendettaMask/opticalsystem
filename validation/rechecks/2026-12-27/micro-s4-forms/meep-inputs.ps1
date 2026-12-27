#requires -Version 7
param([Parameter(Mandatory)][string]$Destination, [ValidateSet(50,60,100,120)][int[]]$Resolutions = @(50,100),
    [switch]$KeepOddMirror)
$ErrorActionPreference = 'Stop'
$inputs = Join-Path $PSScriptRoot '../../2026-12-20/s4-meep-source/inputs'
$lua = Get-Content -LiteralPath (Join-Path $inputs 's4-low.lua') -Raw
$ci = [Globalization.CultureInfo]::InvariantCulture
foreach ($nm in 568,573,574) {
    $radius = if ($nm -eq 568) {95} else {90}
    if ($lua -notmatch "\[$nm\]=\{Titania=\{([^,]+),([^}]+)\},Silica=\{([^,]+),0\}") {throw "Material missing at $nm"}
    $eps = $Matches[1]
    $loss = (2 * [Math]::PI * (1000 / $nm) * [double]$Matches[2] / [double]$eps).ToString('R',$ci)
    $glass = $Matches[3]
    foreach ($resolution in $Resolutions) {
        foreach ($pol in 's','p') {
            $name = "meep-r$radius-w$nm-d$resolution-$pol"
            $ctl = Get-Content (Join-Path $inputs "$name.ctl") -Raw
            # Meep pads the 15-cell x period to an even count when using the mirror.
            if ($resolution -eq 50 -and !$KeepOddMirror) {
                $ctl = $ctl -replace '\(set! symmetries .*', ''
                if ($ctl.Contains('mirror-sym')) { throw "Mirror still enabled in $name" }
            }
            $ctl = $ctl -replace '\(define mat-Titania .*',"(define mat-Titania (make medium (epsilon $eps) (D-conductivity $loss)))"
            $ctl = $ctl -replace '\(define mat-Silica .*',"(define mat-Silica (make medium (epsilon $glass)))"
            if (!$ctl.Contains("(epsilon $eps)") -or !$ctl.Contains("(epsilon $glass)") -or
                !$ctl.Contains("(set! resolution $resolution)") -or !$ctl.Contains("(radius $(([double]$radius / 1000).ToString('R',$ci)))")) {
                throw "Invalid control $name"
            }
            $dir = Join-Path $Destination "$nm-$resolution-$pol"
            [void][IO.Directory]::CreateDirectory($dir)
            [IO.File]::WriteAllText((Join-Path $dir 'model.ctl'), $ctl.Replace([string][char]13,''),[Text.Encoding]::ASCII)
        }
    }
}

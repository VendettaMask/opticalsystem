#requires -Version 7.0
param(
    [Parameter(Mandatory)][string]$S4,
    [ValidateSet('ref', 'nv', 'pol', 'cpx', 'fft', 'sps', 'fft-nv')][string]$Form = 'nv',
    [int[]]$Orders = @(5,9),
    [ValidateSet('pillar', 'small', 'tiny', 'conical', 'rotated')][string]$Case = 'pillar'
)
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path -LiteralPath $S4).Path
if (!$Orders.Count -or @($Orders | Where-Object { $_ -lt 1 -or $_ -gt 19 }).Count) { throw 'Invalid Fourier order' }
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/s4-native-$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($work)
$template = Get-Content -Raw (Join-Path $PSScriptRoot '../../2026-12-20/s4-meep-source/inputs/s4-low.lua')
$template = $template.Replace("`r`n", "`n").Replace('{5,9}', '{' + ($Orders -join ',') + '}')
# S4 examples/convergence/resonance_pos/ref.lua, including the same resolution.
$options = switch ($Form) {
    'ref' { 'S:UseDiscretizedEpsilon(false)' }
    'nv' { 'S:UsePolarizationDecomposition()'; 'S:UseNormalVectorBasis()'; 'S:SetResolution(8)' }
    'pol' { 'S:UsePolarizationDecomposition()'; 'S:SetResolution(8)' }
    'cpx' { 'S:UsePolarizationDecomposition()'; 'S:UseJonesVectorBasis()'; 'S:SetResolution(8)' }
    'fft' { 'S:UseDiscretizedEpsilon(true)'; 'S:SetResolution(8)' }
    'sps' { 'S:UseDiscretizedEpsilon(true)'; 'S:UseSubpixelSmoothing()'; 'S:SetResolution(8)' }
    'fft-nv' { 'S:UsePolarizationDecomposition()'; 'S:UseNormalVectorBasis()'; 'S:UseDiscretizedEpsilon(true)'; 'S:SetResolution(8)' }
}
if ($Case -ne 'pillar') {
    # Reuse the power-flux code of the reference input for the two controls.
    $start = $template.IndexOf('local eps = {')
    $end = $template.IndexOf("local function power")
    $power = $template.Substring($end, $template.IndexOf("end`nend`ndo", $end) - $end)
    if ($Case -in 'small','tiny') {
        $nm = '650.5'; $x = '0.1'; $y = '0.12'; $r = '0.032'; $h = '0.08'; $t = '0.1'
        if ($Case -eq 'tiny') { $r = '0.001' }
        $eps = '5.674732461928821,5.248158057899472E-09'; $base = '2.1214546102907796'
    } else {
        $nm = '591.5'; $r = '0.081'; $h = '0.085'; $t = '0.3'
        $base = '2.1267154077542734'; $eps = "$base,0"
        if ($Case -eq 'conical') { $x = '0.68'; $y = '0.49'; $phi = '31' }
        else { $x = '0.49'; $y = '0.68'; $phi = '121' }
        $power = $power.Replace('{30,90}', "{22,$phi}")
    }
    $template = $template.Substring(0, $start) + @"
local nm = $nm
local S=S4.NewSimulation()
S:SetLattice({$x,0},{0,$y})
S:SetLatticeTruncation('Parallelogramic')
S:SetNumG((2*m+1)^2)
S:AddMaterial('air',{1,0})
S:AddMaterial('Titania',{$eps})
S:AddMaterial('Silica',{$base,0})
S:AddLayer('top',0,'air')
S:AddLayer('L0',$h,'air')
S:SetLayerPatternCircle('L0','Titania',{0,0},$r)
S:AddLayer('base',$t,'Silica')
S:AddLayer('bottom',0,'air')
S:SetFrequency(1000/nm)
$power
end
end
"@
}
$inputPath = Join-Path $work 'input.lua'
$template.Replace('S:SetFrequency(1000/nm)', ($options -join "`n") + "`nS:SetFrequency(1000/nm)") |
    Set-Content -LiteralPath $inputPath -Encoding ascii
& $exe $inputPath
if ($LASTEXITCODE) { throw "S4 failed ($LASTEXITCODE)" }

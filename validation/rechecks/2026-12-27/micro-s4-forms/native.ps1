#requires -Version 7
param(
    [Parameter(Mandatory)][string]$S4,
    [ValidateSet('Closed','Normal','Vector','Jones','Fft','FftNormal','FftVector','FftJones','Subpixel','Experimental','ClosedL','NormalL','VectorL','JonesL','FftL','FftNormalL','FftVectorL','FftJonesL')][string[]]$Forms = @('Closed','Normal','Vector','Jones','Fft','FftNormal','FftVector','FftJones','Subpixel','Experimental','ClosedL','NormalL','VectorL','JonesL','FftL','FftNormalL','FftVectorL','FftJonesL'),
    [int[]]$Orders = @(5,7,9),
    [switch]$Circular,
    [switch]$Layers
)
$ErrorActionPreference='Stop'
$exe = (Resolve-Path -LiteralPath $S4).Path
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/s4-forms-native-$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($work)
$inputPath = Join-Path $work 'forms.lua'
$template = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../../2026-12-20/s4-meep-source/inputs/s4-low.lua')
$template = $template.Replace('{5,9}', '{' + ($Orders -join ',') + '}')
if ($Layers) {
    $template = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../micro-s4-rcwa/orders.lua')
    $template = $template.Replace("'posts','cutoff'", "'posts'").Replace("io.write('cell,pol,m,n,T,R\n')","")
    $template = $template.Replace('S:UseDiscretizedEpsilon(false)', 'S:SetFrequency(1000/nm)')
    $template = $template.Replace('S:SetFrequency(cut and 1/480 or 1000/574)', '')
    $template = $template.Replace('t[i][1]/inc > 1e-8','t[i][1]/inc > 1e-12')
}
if ($Circular) {
    $template = $template.Replace('Parallelogramic','Circular').Replace('S:GetNumG()==','S:GetNumG()<=')
}
$env:OPENBLAS_NUM_THREADS = 2
$env:OMP_NUM_THREADS = 1
if ($Layers) { 'form,cell,pol,m,n,T,R' } else { 'form,order,nm,pT,pR,sT,sR' }
foreach ($name in $Forms) {
    $form = $name.TrimEnd('L')
    $options = @(
        'S:SetResolution(8)'
        if ($form -like 'Fft*' -or $form -eq 'Subpixel') { 'S:UseDiscretizedEpsilon(true)' }
        if ($form -match 'Vector|Normal|Jones') { 'S:UsePolarizationDecomposition()' }
        if ($form -like '*Normal') { 'S:UseNormalVectorBasis()' }
        if ($form -like '*Jones') { 'S:UseJonesVectorBasis()' }
        if ($form -eq 'Subpixel') { 'S:UseSubpixelSmoothing()' }
        if ($form -eq 'Experimental') { 'S:UseExperimentalFMM()' }
        if ($name.EndsWith('L')) { 'S:UseLanczosSmoothing()'; 'S:SetLanczosSmoothingWidth(1.25,2)' }
        if ($Layers) { 'S:SetFrequency(1000/574)' } else { 'S:SetFrequency(1000/nm)' }
    )
    $template.Replace('S:SetFrequency(1000/nm)',($options -join "`n")) | Set-Content -LiteralPath $inputPath -Encoding ascii
    & $exe $inputPath | ForEach-Object { "$name,$_" }
    if ($LASTEXITCODE) { throw "Original S4 failed ($name, $LASTEXITCODE)" }
}

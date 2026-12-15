# Run from PowerShell 7.6 in a fresh process for each build.
param([string]$Assembly, [string]$Label = 'current')
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../../../..").Path
$env:TEMP = $env:TMP = (New-Item -ItemType Directory -Force "$PSScriptRoot/bin/temp").FullName
if (!$Assembly) { $Assembly = "$root/src/OpticalSystemDesign.App/bin/Release/net10.0/OpticalSystemDesign.Core.dll" }
$binary = [IO.File]::ReadAllBytes((Resolve-Path $Assembly).Path)
[void][Reflection.Assembly]::Load($binary)
$engine = [OpticalSystemDesign.Core.Analysis.ImageSimulationEngine]
$flags = [Reflection.BindingFlags]'Static,NonPublic'
$grid = $engine.GetMethod('RenderPsfGrid', $flags)
$importer = [OpticalSystemDesign.Core.FileIO.ZemaxZmxImporter]::new()
$dir = "$root/src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal"
$lens = $importer.ImportFileAsync("$dir/Binocular_System.ZMX").GetAwaiter().GetResult()
$beam = $importer.ImportFileAsync("$dir/Beam Expander.ZMX").GetAwaiter().GetResult()
$report = [ordered]@{ coreSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($binary)) }

function New-ImageConfig([hashtable]$Overrides) {
    $c = [OpticalSystemDesign.Core.Analysis.ImageSimulationConfig]::new()
    $settings = @{
        ImageWidth = 128; ImageHeight = 128; NumRays = 16; PsfSize = 16; Padding = 0
        PsfGridRows = 3; PsfGridColumns = 3; AberrationMode = 'Geometric'; FieldHeight = 0.9
        UseRelativeIllumination = $false; WavelengthsMicrometers = [double[]]@(0.535)
    }
    foreach ($key in $Overrides.Keys) { $settings[$key] = $Overrides[$key] }
    foreach ($key in $settings.Keys) { $c.GetType().GetProperty($key).SetValue($c, $settings[$key]) }
    return $c
}

function Compare-DoubleGrids($First, $Second) {
    $a = [double[]]::new($First.Length)
    $b = [double[]]::new($Second.Length)
    if ($a.Length -ne $b.Length) { throw 'Mismatched array sizes.' }
    [Buffer]::BlockCopy($First, 0, $a, 0, 8 * $a.Length)
    [Buffer]::BlockCopy($Second, 0, $b, 0, 8 * $b.Length)
    $peak = 0.0
    $n = 0
    for ($i = 0; $i -lt $a.Length; $i++) {
        if ($a[$i] -ne $b[$i]) {
            $peak = [Math]::Max($peak, [Math]::Abs($a[$i] - $b[$i]))
            $n++
        }
    }
    return [ordered]@{ values = $a.Length; different = $n; peak = $peak }
}

$source = [OpticalSystemDesign.Core.Analysis.RgbImage]::new([double[,,]]::new(1, 128, 128))
$source.Values[0, 64, 64] = 1
$wave = [OpticalSystemDesign.Core.Domain.Wavelength]::new()
$wave.Nanometers = 535
$report.pitch = foreach ($y in @(0.3, -0.3)) {
    $config = New-ImageConfig @{ FieldCenterX = 0.3; FieldCenterY = $y; AberrationMode = 'None' }
    $image = $engine::Simulate($lens, $source, $config)
    $directions = foreach ($i in @(-1, 1)) {
        foreach ($j in @(-1, 1)) {
            $ray = $lens.TraceGenericFinalSample((0.3 + $i * 0.3 / 128), ($y + $j * 0.3 / 128), 0, 0, 0.535, $lens.RayAimingEnabled)
            $d = $lens.SurfaceGroup.Items[-1].CoordinateSystem.ToLocalDirection($ray.Direction)
            [ordered]@{ x = $d.X; y = $d.Y }
        }
    }
    [ordered]@{ fieldY = $y; actual = $image.DetectorPixelPitch; corners = $directions }
}
$auto = $grid.Invoke($null, @($lens, (New-ImageConfig @{})))
$manual = $grid.Invoke($null, @($lens, (New-ImageConfig @{ PixelSizeDirectionCosines = 0.00025 })))
$report.gridDetectorPitch = Compare-DoubleGrids $auto.Values $manual.Values
$report.basis = foreach ($model in @($lens, $beam)) {
    $isLens = [object]::ReferenceEquals($model, $lens)
    $height = if ($isLens) { 0.7 } else { 0.1 }
    $rotation = if ($isLens) { 90 } else { 270 }
    $external = [OpticalSystemDesign.Core.Analysis.RgbImage]::new([double[,,]]::new(1, 96, 64))
    $a = $engine::GenerateBasis($model, $wave, (New-ImageConfig @{
        SourceImage = $external; SourceRotationDegrees = $rotation; Oversampling = 2; Padding = 7; FieldHeight = $height
    }))
    $b = $engine::GenerateBasis($model, $wave, (New-ImageConfig @{ ImageWidth = 192; ImageHeight = 128; FieldHeight = $height }))
    [ordered]@{ rotation = $rotation; mean = Compare-DoubleGrids $a.MeanPsf $b.MeanPsf
        coefficients = Compare-DoubleGrids $a.CoefficientGrid $b.CoefficientGrid }
}
$report.pointControls = foreach ($p in @(@(64,48,32,24), @(33,27,11,9), @(129,97,129,97), @(109,1,109,1), @(43,25,21,12))) {
    $config = New-ImageConfig @{
        ImageWidth = $p[0]; ImageHeight = $p[1]; OutputWidth = $p[2]; OutputHeight = $p[3]
        PsfGridRows = 1; PsfGridColumns = 1; PsfSize = 9; AberrationMode = 'None'; FieldHeight = 0.001
    }
    $g = $grid.Invoke($null, @($lens, $config))
    $active = foreach ($y in 0..($g.Height - 1)) {
        foreach ($x in 0..($g.Width - 1)) {
            if ($g.Values[0, $y, $x] -gt 0) { [ordered]@{ x = $x; y = $y; value = $g.Values[0, $y, $x] } }
        }
    }
    [ordered]@{ dimensions = $p; cells = @($active | Where-Object { $null -ne $_ }) }
}
$report | ConvertTo-Json -Depth 9 | Set-Content "$PSScriptRoot/$Label.json" -Encoding utf8

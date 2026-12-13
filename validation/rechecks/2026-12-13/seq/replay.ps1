# Replay local ray reports with the installed Release Core, without opening the app.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../../../..").Path
$study = Join-Path $root 'artifacts/validation/accuracy-20261212/study'
$dll = Join-Path $root 'src/OpticalSystemDesign.Core/bin/Release/net10.0/OpticalSystemDesign.Core.dll'
$binary = [IO.File]::ReadAllBytes($dll)
$null = [Reflection.Assembly]::Load($binary)
$reader = [OpticalSystemDesign.Core.FileIO.ZemaxZmxImporter]::new()
$requests = Get-Content "$study/rows.json" -Raw | ConvertFrom-Json -AsHashtable
$models = Get-Content "$study/models.json" -Raw | ConvertFrom-Json -AsHashtable
$outputs = foreach ($id in 984,1001,1316,1333,2064,2081,2086,2103) {
    $request = $requests[$id - 1]
    $model = $models[$request.lensIndex - 1]
    $file = Join-Path $root "src/OpticalSystemDesign.App/Assets/SequentialExamples/$($request.lens)"
    if ($request.index -ne $id -or (Get-FileHash $file).Hash -ne $model.sourceSha256) { throw "Source mismatch $id" }
    $set = $reader.ImportConfigurationSetFileAsync($file).GetAwaiter().GetResult()
    $optic = $set.Configurations[$request.configuration - 1]
    $before = Get-Content "$study/analyses/$('{0:D4}' -f $id)/data.json" -Raw | ConvertFrom-Json -AsHashtable
    $v = $before['values']
    $current = [OpticalSystemDesign.Core.Analysis.SingleRayTraceAnalysis]::new(
        $optic, $v.FieldSelection, 0, 0, $v.WavelengthNumber, $v.PupilPx, $v.PupilPy, $false,
        '方向余弦', ($v.RayAiming -eq 'Paraxial'), $false).GenerateData().Values['RealRayData']
    $native = Join-Path $request.legacyPath 'native/data.txt'
    $text = Get-Content -LiteralPath $native -Encoding Unicode
    if ($current.Count -ne $v.RealRayData.Count) { throw "Surface count mismatch $id" }
    $samples = for ($n = 0; $n -lt $current.Count; $n++) {
        $row = $current[$n]
        $original = $v.RealRayData[$n]
        $s = [int]$row[0]
        $source = $model.sourceSurfaceNumbers[$request.configuration - 1][$s]
        $line = $text | Where-Object { $_ -match "^\s*$source\s+" } | Select-Object -First 1
        if (-not $line) { throw "No native row $id / $source" }
        $degrees = [double]($line.Trim() -split '\s+')[10]
        foreach ($col in 0..9 + 11) {
            if ($row[$col] -ne $original[$col]) { throw "Unexpected propagation change $id / $s / $col" }
        }
        [ordered]@{
            surface = $s
            sourceSurface = $source
            native = $degrees
            before = $original[10]
            after = $row[10]
            beforeAbs = [Math]::Abs($degrees - $original[10])
            afterAbs = [Math]::Abs($degrees - $row[10])
        }
    }
    [ordered]@{
        index = $id
        lens = $request.lens
        configuration = $request.configuration
        field = $v.FieldSelection
        sourceSha256 = $model.sourceSha256
        reportSha256 = (Get-FileHash -LiteralPath $native).Hash
        samples = @($samples)
    }
}
[ordered]@{
    coreSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($binary))
    unit = 'degree'
    rows = $outputs
} | ConvertTo-Json -Depth 8 | Set-Content "$PSScriptRoot/incidence.json" -Encoding utf8
$outputs | ForEach-Object {
    $max = ($_.samples.afterAbs | Measure-Object -Maximum).Maximum
    Write-Host $_.index ($_.samples.beforeAbs | Measure-Object -Maximum).Maximum $max
    if ($max -gt 1e-6) { throw "Incidence error $($_.index)" }
}

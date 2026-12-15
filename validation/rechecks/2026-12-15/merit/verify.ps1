# PowerShell 7.6 / .NET 10, after a normal Release build. No desktop session required.
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot/../../../..").Path
$env:TEMP = $env:TMP = (New-Item -ItemType Directory -Force "$PSScriptRoot/bin/temp").FullName
$dll = Join-Path $repo 'src/OpticalSystemDesign.App/bin/Release/net10.0/OpticalSystemDesign.Core.dll'
[void][Reflection.Assembly]::Load([IO.File]::ReadAllBytes($dll))
$assets = Join-Path $repo 'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'
$materials = [OpticalSystemDesign.Core.Materials.MaterialRegistry]::new()
$cases = [ordered]@{}
foreach ($file in @('Miscellaneous/Freeform optimization.zmx', 'LightningTrace/Lightning Trace Optimization Demonstration.ZMX')) {
    $path = Join-Path $assets $file
    $read = [OpticalSystemDesign.Core.FileIO.ZemaxNonSequentialReader]::Read($path)
    if (!$read.CanApply) { throw "Import failed for $path" }
    $doc = $read.OpenDocument()
    $result = [OpticalSystemDesign.Core.FileIO.ZemaxNscMeritEvaluator]::Evaluate($doc, $materials)
    $export = Join-Path "$PSScriptRoot/bin" $doc.OriginalDesign.FileName
    $doc.OriginalDesign.ExportOriginalAsync($export).GetAwaiter().GetResult() | Out-Null
    if ((Get-FileHash -LiteralPath $export).Hash -ne $read.SourceSha256) { throw "Archive changed" }
    $cases[$file] = [ordered]@{ sourceSha256 = $read.SourceSha256; exportIdentical = $true; result = $result }
    if ($file.StartsWith('Miscellaneous')) {
        if (!$result.Complete -or $result.TraceCount -ne 1) { throw "Incomplete evaluation" }
        # A second independent ordinary trace, using the imported settings and the single source.
        $tracer = [OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer]::new()
        $raw = $tracer.Trace($doc, $materials)
        $frame = $raw.Detectors | Where-Object DetectorId -EQ $doc.Objects[3].Id
        if ($frame.AngularPowerByWavelength.Count -ne 1) { throw 'Unexpected spectrum' }
        $cases[$file].sourceRays = [OpticalSystemDesign.Core.NonSequential.NonSequentialDocumentTracer]::SourceRayCount($doc)
        $cases[$file].segments = $raw.TotalSegmentCount
        $cases[$file].powerWatts = $frame.TotalPowerWatts
        $data = [ordered]@{ angular = $frame.AngularPowerByWavelength[1]; spatial = $frame.PowerByWavelength[1] }
        $data | ConvertTo-Json -Depth 6 -Compress | Set-Content "$PSScriptRoot/bin/frames.json" -Encoding utf8
    } elseif ($result.Complete -or $result.TraceCount -ne 0) { throw 'LightningTrace must not fall back to ordinary rays.' }
}
[ordered]@{ coreSha256 = (Get-FileHash $dll).Hash; cases = $cases } |
    ConvertTo-Json -Depth 8 | Set-Content "$PSScriptRoot/rows.json" -Encoding utf8

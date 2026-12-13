$ErrorActionPreference = 'Stop'
function Read-GrinLines([string]$Name) {
    Get-Content -LiteralPath (Join-Path $PSScriptRoot "$Name.jsonl") | ForEach-Object { $_ | ConvertFrom-Json }
}
function Get-GrinMedian([object[]]$Rows, [string]$Field) {
    $values = @($Rows | Select-Object -Last 7 | ForEach-Object { $_.$Field } | Sort-Object)
    if ($values.Count -ne 7) { throw 'Incomplete microbenchmark.' }
    $values[3]
}
$reference = Read-GrinLines 'kernel-before'
$timings = foreach ($test in 'before','packed','vectors','rk','query','scalar') {
    $rows = Read-GrinLines "kernel-$test"
    if ($rows.Count -ne 10) { throw "Incomplete $test." }
    foreach ($row in $rows) {
        if ($row.evals -ne $reference[0].evals -or $row.paths -ne $reference[0].paths -or $row.fields -ne $reference[0].fields) {
            throw "Numerical difference in $test."
        }
    }
    [ordered]@{ stage=$test; msField=Get-GrinMedian $rows msField; msPath=Get-GrinMedian $rows msPath }
}
$old = Read-GrinLines 'analysis-499-full'
$new = Read-GrinLines 'analysis-499-kernel'
$controls = Read-GrinLines 'controls-original'
if ($controls.Count -ne 6 -or $controls[4].hash -eq $controls[5].hash) { throw 'Incomplete mutation control.' }
foreach ($test in 'controls-kernel','controls-noavx') {
    $actual = Read-GrinLines $test
    if ($actual.Count -ne 6 -or $actual[0].core -eq $controls[0].core) { throw "Invalid paired assemblies in $test." }
    for ($k=0; $k -lt $controls.Count; $k++) {
        if ($controls[$k].hash -ne $actual[$k].hash) { throw "Changed trajectory in $test ($k)." }
    }
}
$saved = Read-GrinLines 'vectorized'
$replay = Read-GrinLines 'kernel-retained'
if ($replay.Count -ne 7 -or ($replay | Where-Object {
    $_.sha -ne $saved[0].sha -or $_.evals -ne $saved[0].evals -or $_.steps -ne $saved[0].steps -or
    $_.exceptions -ne 0 -or $_.reached -ne $saved[0].reached
})) { throw 'Retained trajectory mismatch.' }
$common = 0
for ($i=0; $i -lt $new.Count -and $null -ne $new[$i].step; $i++) {
    if ($old[$i].info.rays -ne $new[$i].info.rays -or
        ($old[$i].step | ConvertTo-Json -Depth 12 -Compress) -cne ($new[$i].step | ConvertTo-Json -Depth 12 -Compress) -or
        ($old[$i].phase | ConvertTo-Json -Depth 12 -Compress) -cne ($new[$i].phase | ConvertTo-Json -Depth 12 -Compress)) {
        throw "Mismatch in dense or standard trial at index $i."
    }
    ++$common
}
$finalMatch = $false
if ($new[-1].report) {
    $finalMatch = $old.Count -eq $new.Count -and $old[-1].info.rays -eq $new[-1].info.rays -and
      ($old[-1] | Select-Object -ExcludeProperty info -Property * | ConvertTo-Json -Depth 12 -Compress) -ceq
      ($new[-1] | Select-Object -ExcludeProperty info -Property * | ConvertTo-Json -Depth 12 -Compress)
    if (!$finalMatch) { throw 'Reported final convergence or pupil data changed.' }
}
[ordered]@{
    pointCount=262144; rayCount=484; evaluations=$reference[0].evals; fields=$reference[0].fields; paths=$reference[0].paths
    medians=$timings; equalTrials=$common; original=$old[-1].info; candidate=$new[-1].info
    pairedRays=($controls | Measure-Object rays -Sum).Sum; pairedPoints=($controls | Measure-Object points -Sum).Sum
    originalCore=$controls[0].core; candidateCore=$actual[0].core; retainedSha=$replay[0].sha
    sameFinalReport=$finalMatch; cancelled=$new[-1].cancel -eq $true
    validatedWithin900s=$finalMatch -and $new[-1].report.Validated -and $new[-1].info.seconds -le 900
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath (Join-Path $PSScriptRoot 'kernel-summary.json') -Encoding utf8

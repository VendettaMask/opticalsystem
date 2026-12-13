param([string]$Root = "$HOME/Documents/Zemax/Samples/Non-sequential")
$ErrorActionPreference = "Stop"
$prior = Get-Content "$PSScriptRoot/../verification/nsc-import-audit.json" -Raw | ConvertFrom-Json
$rows = foreach($r in Import-Csv "$PSScriptRoot/../catalog.csv" | Where-Object { $_.file -like 'LightningTrace/*' -and $_.blockers }) {
    $path = Join-Path $Root $r.file
    if ((Get-FileHash -LiteralPath $path).Hash -ne $r.sha256) { throw "Original file mismatched" }
    $audit = $prior | Where-Object file -eq ($r.file.Replace('/','\'))
    $raw = Get-Content -LiteralPath $path
    $obj = @()
    $i = 0
    foreach ($line in $raw) {
        ++$i
        $t = $line.Trim() -split '\s+'
        if ($t[0] -eq 'NSOH') {
            $item = [ordered]@{number=$obj.Count+1; line=$i; heading=$line.Trim(); data=[ordered]@{}; ar=@()}
            $obj += $item
        }
        if ($t[0] -eq 'NSOV') { $item.poseSolve = $line.Trim() }
        if ($t[0] -eq 'NSOD' -and [double]$t[2] -ne 0) { $item.data[$t[1]] = [double]$t[2] }
        if ($line -match 'NSCS 1 (\d+) AR\s*$') { $item.ar += [int]$Matches[1] }
        if ($line -match 'NSCS 7 3 ' -and $obj.Count -eq 1) { $item.spectrum = $line.Trim() }
    }
    if ($obj.Count -ne $audit.objects) { throw "Object count mismatch" }
    $rays = [long]$obj[0].data['2']
    [ordered]@{
        file=$r.file;sha256=$r.sha256; priorMapped=$audit.mapped; priorCanApply=$audit.CanApply
        priorBlockers=@($audit.blocking | Group-Object Message | Select-Object Count,Name)
        globals=@($raw -match '^(MODE|FTYP|ENVD|UNIT|PWAV|NSCD) ')
        wavm=@($raw -match '^WAVM ' | ForEach-Object {($_ -split ' ')[2]} | Group-Object | Select-Object Count,Name)
        objects=$obj; minimumTwoEvaluationRays=$rays*2
        operands=@($raw -match '^(REAB|REAY|DIVI|DMFS|NSLT|NSDD|OPGT|TRAC|MNCA|MXCA|MNEA|MNCG|MXCG|MNEG) ')
    }
}
if ($rows.Count -ne 2) { throw "Expected two blocked files" }
$rows | ConvertTo-Json -Depth 8 | Set-Content "$PSScriptRoot/audit.json" -Encoding utf8

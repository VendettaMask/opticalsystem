#requires -Version 7
param([Parameter(Mandatory)][string]$S4,
      [ValidateSet(5,9,17,19,21,23,25)][int[]]$Orders = @(17,19,21),
      [ValidateSet(568,573,574)][int[]]$Nm = @(573,574,568),
      [ValidateRange(1,2)][int]$Workers = 1)
$ErrorActionPreference = 'Stop'
$exe = (Resolve-Path $S4).Path
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/refine-native-$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($work)
$template = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot '../../2026-12-20/s4-meep-source/inputs/s4-low.lua')
foreach ($loop in 'ipairs({5,9})','ipairs({573,574})','ipairs({568})') {
    if (!$template.Contains($loop)) {throw 'Unexpected reference control'}
}
if (!$Orders.Count -or !$Nm.Count -or ($Orders | Sort-Object -Unique).Count -ne $Orders.Count -or
    ($Nm | Sort-Object -Unique).Count -ne $Nm.Count) {throw 'Use distinct orders and wavelengths'}
Write-Verbose "Independent S4 runs in $work"
$jobs = foreach ($order in $Orders) {
    foreach ($wave in $Nm) {
        $path = Join-Path $work "$order-$wave"
        $pair = if ($wave -ne 568) { "$wave" } else { '' }
        $single = if ($wave -eq 568) { "$wave" } else { '' }
        $lua = $template.Replace('ipairs({5,9})',"ipairs({$order})").
            Replace('ipairs({573,574})',"ipairs({$pair})").Replace('ipairs({568})',"ipairs({$single})")
        $lua | Set-Content -LiteralPath "$path.lua" -Encoding ascii
        [pscustomobject]@{ Base=$path; Prefix="$order,$wave," }
    }
}
# Keep the BLAS settings local to each child. A completed wavelength survives interruption.
$jobs | ForEach-Object -ThrottleLimit $Workers -Parallel {
    $ErrorActionPreference = 'Stop'
    $base = $_.Base
    $start = [Diagnostics.ProcessStartInfo]::new($using:exe)
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.ArgumentList.Add("$base.lua")
    $start.Environment['OPENBLAS_NUM_THREADS'] = '4'
    $start.Environment['OMP_NUM_THREADS'] = '1'
    $proc = [Diagnostics.Process]::Start($start)
    try {
        $row = $proc.StandardOutput.ReadToEnd().Trim()
        $proc.WaitForExit()
        if ($proc.ExitCode -or !$row.StartsWith($_.Prefix) -or $row.Contains("`n") -or $row.Split(',').Length -ne 6) {
            throw "Original S4 failed for $base ($($proc.ExitCode))"
        }
        $row | Set-Content -LiteralPath "$base.csv" -Encoding ascii
    } finally { $proc.Dispose() }
}
'order,nm,pT,pR,sT,sR'
foreach ($job in $jobs) { Get-Content -LiteralPath "$($job.Base).csv" }

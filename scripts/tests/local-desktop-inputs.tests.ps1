#requires -Version 5.1
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../lib/local-desktop.ps1')
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('optical-source-check-' + [Guid]::NewGuid().ToString('N'))
$paths = Get-LocalDesktopPaths $scratch
$app = Join-Path $scratch 'src/OpticalSystemDesign.App'
$shared = Join-Path $scratch 'src/Shared'
$images = Join-Path $scratch 'docs/assets/user-guide/nested'
foreach ($directory in @($app, $shared, $images, (Split-Path $paths.Receipt -Parent))) {
    $null = New-Item -ItemType Directory -Path $directory -Force
}
[IO.File]::WriteAllText((Join-Path $app 'OpticalSystemDesign.App.csproj'), '<Project><ItemGroup><ProjectReference Include="../Shared/Shared.csproj"/><AvaloniaResource Include="../../docs/assets/user-guide/**/*.png"/></ItemGroup></Project>')
[IO.File]::WriteAllText((Join-Path $shared 'Shared.csproj'), '<Project/>')
[IO.File]::WriteAllText((Join-Path $app 'Program.cs'), 'version-one')
[IO.File]::WriteAllText((Join-Path $shared 'Core.cs'), 'shared-one')
[IO.File]::WriteAllText((Join-Path $images 'figure.png'), 'resource-one')
$script:builds = 0
$script:lastRestore = $false
$checks = New-Object 'Collections.Generic.List[string]'
function Check([bool]$Condition, [string]$Name) {
    if (-not $Condition) { throw "Failed: $Name" }
    $checks.Add($Name)
}
$verifier = {
    param($p)
    if (Test-Path -LiteralPath $p.Pending) { throw 'Interrupted build' }
    Get-Content -LiteralPath $p.Receipt -Raw | ConvertFrom-Json
}
$successfulBuilder = {
    param($inputs, $restore)
    $script:builds++
    $script:lastRestore = $restore
    [IO.File]::WriteAllText($paths.Receipt, (@{ Inputs = $inputs } | ConvertTo-Json -Depth 5))
    if (Test-Path -LiteralPath $paths.Pending) { Remove-Item -LiteralPath $paths.Pending }
}
try {
    $first = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check ($first.Rebuilt -and $script:builds -eq 1 -and $script:lastRestore) 'Missing receipt builds before proceeding'
    $same = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check (-not $same.Rebuilt -and $script:builds -eq 1) 'Unchanged inputs skip compilation'
    $stamp = (Get-Item -LiteralPath (Join-Path $app 'Program.cs')).LastWriteTimeUtc
    [IO.File]::WriteAllText((Join-Path $app 'Program.cs'), 'version-two')
    (Get-Item -LiteralPath (Join-Path $app 'Program.cs')).LastWriteTimeUtc = $stamp
    $null = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check ($script:builds -eq 2 -and -not $script:lastRestore) 'Same length and timestamp still detect changed source bytes'
    [IO.File]::WriteAllText((Join-Path $shared 'Core.cs'), 'shared-two')
    $null = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check ($script:builds -eq 3) 'Referenced project source changes rebuild'
    [IO.File]::WriteAllText((Join-Path $app 'Added.cs'), 'added')
    $null = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check ($script:builds -eq 4) 'New source files rebuild'
    Move-Item -LiteralPath (Join-Path $app 'Added.cs') -Destination (Join-Path $app 'Renamed.cs')
    $null = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check ($script:builds -eq 5) 'Source renames rebuild'
    Remove-Item -LiteralPath (Join-Path $app 'Renamed.cs')
    $null = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check ($script:builds -eq 6) 'Source deletions rebuild'
    [IO.File]::WriteAllText((Join-Path $images 'figure.png'), 'resource-two')
    $null = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check ($script:builds -eq 7 -and -not $script:lastRestore) 'External recursive resource changes rebuild'
    [IO.File]::WriteAllText((Join-Path $scratch 'Directory.Build.props'), '<Project/>')
    $null = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check ($script:builds -eq 8 -and $script:lastRestore) 'Build metadata changes request locked restore'
    [IO.File]::WriteAllText((Join-Path $app 'packages.lock.json'), '{}')
    $null = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check ($script:builds -eq 9 -and $script:lastRestore) 'Dependency lock changes request locked restore'
    $null = New-Item -ItemType Directory -Path (Join-Path $app 'obj') -Force
    [IO.File]::WriteAllText((Join-Path $app 'obj/generated.cs'), 'generated output')
    [IO.File]::WriteAllText((Join-Path $scratch 'docs/README.md'), 'guide prose')
    $null = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check ($script:builds -eq 9) 'Generated output and unrelated documentation do not rebuild'
    [IO.File]::WriteAllText($paths.Pending, 'interrupted')
    $null = Invoke-LocalDesktopPreparation $paths $successfulBuilder $verifier
    Check ($script:builds -eq 10) 'Interrupted build is retried rather than reused'
    [IO.File]::WriteAllText((Join-Path $app 'Program.cs'), 'broken-source')
    $proceeded = $false
    try { $null = Invoke-LocalDesktopPreparation $paths { throw 'Build failed' } $verifier; $proceeded = $true }
    catch { if ($_.Exception.Message -ne 'Build failed') { throw } }
    Check (-not $proceeded) 'Build failure prevents proceeding to application launch'
    $proceeded = $false
    try {
        $null = Invoke-LocalDesktopPreparation $paths {
            param($inputs, $restore)
            & $successfulBuilder $inputs $restore
            [IO.File]::WriteAllText((Join-Path $app 'Program.cs'), 'changed-during-build')
        } $verifier
        $proceeded = $true
    }
    catch { if ($_.Exception.Message -notlike 'Source changed during preparation*') { throw } }
    Check (-not $proceeded) 'Concurrent source changes prevent proceeding to application launch'
    [pscustomobject]@{ Passed = $checks.Count; Checks = @($checks.ToArray()); ApplicationGuiLaunched = $false } | ConvertTo-Json -Depth 4
}
finally {
    $resolved = [IO.Path]::GetFullPath($scratch)
    $temporaryRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
    if (-not $resolved.StartsWith($temporaryRoot, [StringComparison]::OrdinalIgnoreCase) -or
        -not (Split-Path $resolved -Leaf).StartsWith('optical-source-check-')) { throw 'Unsafe fixture cleanup path' }
    Remove-Item -LiteralPath $resolved -Recurse
}

#requires -Version 5.1
param([Parameter(Mandatory = $true)][string]$RepositoryRoot)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '../lib/local-desktop.ps1')
$paths = Get-LocalDesktopPaths $RepositoryRoot
$verified = Assert-LocalDesktopReceipt $paths
$scratch = Join-Path ([IO.Path]::GetTempPath()) ('optical-local-launch-' + [Guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
$fixture = Join-Path $scratch 'payload'
$null = New-Item -ItemType Directory -Path $fixture
[IO.File]::WriteAllText((Join-Path $fixture 'OpticalSystemDesign.App.exe'), 'host')
[IO.File]::WriteAllText((Join-Path $fixture 'OpticalSystemDesign.App.dll'), 'current build')
$testPaths = [pscustomobject]@{ Root = $paths.Root; Output = $fixture; Executable = Join-Path $fixture 'OpticalSystemDesign.App.exe'; Receipt = Join-Path $scratch 'build.json'; Pending = Join-Path $scratch 'build.pending' }
$fixtureReceipt = [ordered]@{ Schema = 1; RepositoryRoot = $testPaths.Root; Output = $fixture; Executable = $testPaths.Executable; Files = @(Get-LocalDesktopPayload $fixture) }
$rejected = 0
function Expect-Rejection([scriptblock]$Test, [string]$Reason) {
    try { & $Test | Out-Null }
    catch {
        if ($_.Exception.Message -notlike "*$Reason*") { throw }
        $script:rejected++
        return
    }
    throw "An invalid launcher state was accepted: $Reason"
}
function Write-FixtureReceipt {
    [IO.File]::WriteAllText($testPaths.Receipt, ($fixtureReceipt | ConvertTo-Json -Depth 8))
}
try {
    Expect-Rejection { Assert-LocalDesktopReceipt $testPaths } 'No verified local build'
    Write-FixtureReceipt
    [IO.File]::WriteAllText($testPaths.Pending, 'interrupted build')
    Expect-Rejection { Assert-LocalDesktopReceipt $testPaths } 'did not finish'
    Remove-Item -LiteralPath $testPaths.Pending
    $fixtureReceipt.RepositoryRoot = Join-Path $scratch 'old-checkout'
    Write-FixtureReceipt
    Expect-Rejection { Assert-LocalDesktopReceipt $testPaths } 'different checkout'
    $fixtureReceipt.RepositoryRoot = $paths.Root
    Write-FixtureReceipt
    [IO.File]::WriteAllText((Join-Path $fixture 'OpticalSystemDesign.App.dll'), 'stale build')
    Expect-Rejection { Assert-LocalDesktopReceipt $testPaths } 'changed or is incomplete'
    [IO.File]::WriteAllText((Join-Path $fixture 'OpticalSystemDesign.App.dll'), 'current build')
    Remove-Item -LiteralPath (Join-Path $fixture 'OpticalSystemDesign.App.exe')
    Expect-Rejection { Assert-LocalDesktopReceipt $testPaths } 'file set changed'
    [IO.File]::WriteAllText((Join-Path $fixture 'OpticalSystemDesign.App.exe'), 'host')
    [IO.File]::WriteAllText((Join-Path $fixture 'old.Core.dll'), 'mixed output')
    Expect-Rejection { Assert-LocalDesktopReceipt $testPaths } 'file set changed'
    Remove-Item -LiteralPath (Join-Path $fixture 'old.Core.dll')
    # A complete-looking build with no workspace catalog must also fail closed.
    Expect-Rejection { Assert-LocalDesktopReceipt $testPaths } 'workspaces.json'
    [pscustomobject]@{ Passed = 8; RejectedInvalidStates = $rejected; Samples = $verified.Samples; Windows = $verified.Windows; ApplicationLaunched = $false } | ConvertTo-Json
}
finally {
    # Only individual fixture files are removed; never recurse over a computed directory.
    Get-ChildItem -LiteralPath $fixture -File | Remove-Item
    Remove-Item -LiteralPath $fixture
    Get-ChildItem -LiteralPath $scratch -File | Remove-Item
    Remove-Item -LiteralPath $scratch
}

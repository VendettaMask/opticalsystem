# Shared by the local Windows launcher and its off-screen regression checks.
Set-StrictMode -Version Latest
. (Join-Path $PSScriptRoot 'local-desktop-inputs.ps1')

function Get-LocalDesktopPaths([string]$RepositoryRoot) {
    $root = [IO.Path]::GetFullPath($RepositoryRoot).TrimEnd('\', '/')
    $output = Join-Path $root 'src/OpticalSystemDesign.App/bin/Release/net10.0'
    [pscustomobject]@{
        Root = $root
        Output = $output
        Executable = Join-Path $output 'OpticalSystemDesign.App.exe'
        Receipt = Join-Path $root 'artifacts/local-desktop/build.json'
        Pending = Join-Path $root 'artifacts/local-desktop/build.pending'
        Lock = Join-Path $root 'artifacts/local-desktop/launch.lock'
    }
}

function Invoke-WithLocalDesktopLock([string]$Path, [scriptblock]$Operation, [TimeSpan]$Timeout = [TimeSpan]::FromMinutes(10)) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    while ($true) {
        try {
            $gate = [IO.File]::Open($Path, [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite, [IO.FileShare]::None)
            break
        }
        catch [IO.IOException] {
            $code = $_.Exception.GetBaseException().HResult -band 0xffff
            if ($code -notin @(32, 33)) { throw }
            if ($timer.Elapsed -ge $Timeout) {
                throw 'Another local build or launch is still in progress. Wait for it to finish, then try again.'
            }
            Start-Sleep -Milliseconds 250
        }
    }
    try { & $Operation }
    finally { $gate.Dispose() }
}

function Get-LocalDesktopHash([string]$Path) {
    (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Get-LocalDesktopPayload([string]$Output) {
    $prefix = [IO.Path]::GetFullPath($Output).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    @(Get-ChildItem -LiteralPath $Output -Recurse -File | Where-Object Extension -ne '.pdb' |
        Sort-Object FullName | ForEach-Object {
            [pscustomobject]@{
                Path = $_.FullName.Substring($prefix.Length).Replace('\', '/')
                Sha256 = Get-LocalDesktopHash $_.FullName
            }
        })
}

function Assert-LocalDesktopSamples($Paths) {
    $source = Join-Path $Paths.Root 'src/OpticalSystemDesign.App/Assets/SequentialExamples'
    $destination = Join-Path $Paths.Output 'Examples/Sequential'
    $index = Get-Content -LiteralPath (Join-Path $source 'index.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $profiles = Get-Content -LiteralPath (Join-Path $destination 'workspaces.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    $profileNames = @($profiles.PSObject.Properties.Name)
    if ($index.Files.Count -ne 95 -or $profileNames.Count -ne 95) {
        throw 'Expected all 95 sequential sample prescriptions and workspace profiles.'
    }
    if ((Get-LocalDesktopHash (Join-Path $source 'workspaces.json')) -ne
        (Get-LocalDesktopHash (Join-Path $destination 'workspaces.json'))) {
        throw 'Output workspace profiles differ from the active source checkout. Run the local build.'
    }
    foreach ($sample in $index.Files) {
        if ($profileNames -cnotcontains $sample.RelativePath -or
            (Get-LocalDesktopHash (Join-Path $destination $sample.RelativePath)) -ne $sample.Sha256) {
            throw "Missing or mismatched sample/profile: $($sample.RelativePath)"
        }
    }
    function Count-LocalWorkspaceWindows($Node) {
        $windows = $Node.PSObject.Properties['windows']
        if ($windows) { return @($windows.Value).Count }
        $count = 0
        foreach ($child in $Node.children) { $count += Count-LocalWorkspaceWindows $child }
        return $count
    }
    $count = 0
    foreach ($profile in $profiles.PSObject.Properties) { $count += Count-LocalWorkspaceWindows $profile.Value.layout }
    if ($count -ne 464) { throw "Expected 464 recorded sample windows, found $count." }
    [pscustomobject]@{ Samples = 95; Windows = $count }
}

function Assert-LocalDesktopReceipt($Paths) {
    if (Test-Path -LiteralPath $Paths.Pending) { throw 'The last local build did not finish. Run Build-OpticalSystemDesign.ps1 first.' }
    if (-not (Test-Path -LiteralPath $Paths.Receipt)) { throw 'No verified local build. Run Build-OpticalSystemDesign.ps1 first.' }
    $receipt = Get-Content -LiteralPath $Paths.Receipt -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($receipt.Schema -ne 1 -or $receipt.RepositoryRoot -ne $Paths.Root -or
        $receipt.Output -ne $Paths.Output -or $receipt.Executable -ne $Paths.Executable) {
        throw 'Build receipt belongs to a different checkout or output directory.'
    }
    $actual = @(Get-LocalDesktopPayload $Paths.Output)
    if ($actual.Count -ne $receipt.Files.Count) { throw 'The local output file set changed. Run the local build.' }
    # Windows PowerShell and PowerShell 7 use different collation tables. Match
    # by identity rather than relying on the order returned by Sort-Object.
    $recorded = @{}
    foreach ($file in $receipt.Files) { $recorded[$file.Path] = $file }
    foreach ($file in $actual) {
        if (-not $recorded.ContainsKey($file.Path) -or $file.Path -cne $recorded[$file.Path].Path -or
            $file.Sha256 -ne $recorded[$file.Path].Sha256) {
            throw "Local build changed or is incomplete: $($file.Path). Run the local build."
        }
    }
    $null = Assert-LocalDesktopSamples $Paths
    return $receipt
}

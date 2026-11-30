#requires -Version 5.1
param(
    [ValidateSet('Build', 'Verify', 'Prepare', 'Start')][string]$Action = 'Verify',
    [switch]$Restore,
    [switch]$ShowErrors
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib/local-desktop.ps1')
$paths = Get-LocalDesktopPaths (Split-Path $PSScriptRoot -Parent)

function Build-LocalDesktop($inputs, [bool]$restoreDependencies) {
        $running = @(Get-Process -Name 'OpticalSystemDesign.App' -ErrorAction SilentlyContinue |
            Where-Object { $_.Path -eq $paths.Executable })
        if ($running.Count) { throw 'This build is running. Save and close it before rebuilding; no process was stopped.' }
        $null = New-Item -ItemType Directory -Path (Split-Path $paths.Receipt -Parent) -Force
        [IO.File]::WriteAllText($paths.Pending, [DateTime]::UtcNow.ToString('o'))
        $previousConsoleOutputEncoding = [Console]::OutputEncoding
        $previousOutputEncoding = $OutputEncoding
        Push-Location $paths.Root
        try {
            # dotnet emits UTF-8 when redirected; Windows PowerShell may otherwise decode it as the OEM code page.
            $utf8 = New-Object Text.UTF8Encoding $false
            [Console]::OutputEncoding = $utf8
            $OutputEncoding = $utf8
            $project = 'src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj'
            if ($Restore -or $restoreDependencies -or -not (Test-Path -LiteralPath 'src/OpticalSystemDesign.App/obj/project.assets.json')) {
                & dotnet restore $project --locked-mode
                if ($LASTEXITCODE -ne 0) { throw "Locked restore failed ($LASTEXITCODE)." }
            }
            & dotnet build $project -c Release --no-restore -m:1 -nr:false -v:minimal
            if ($LASTEXITCODE -ne 0) { throw "Local build failed ($LASTEXITCODE). No launch was performed." }
            $commit = & git rev-parse HEAD
            if ($LASTEXITCODE -ne 0) { throw 'Cannot identify the built checkout.' }
        }
        finally {
            try {
                [Console]::OutputEncoding = $previousConsoleOutputEncoding
                $OutputEncoding = $previousOutputEncoding
            }
            finally { Pop-Location }
        }
        $samples = Assert-LocalDesktopSamples $paths
        if ((Get-LocalDesktopInputs $paths).Sha256 -ne $inputs.Sha256) {
            throw 'Source changed during the build. No application was started; run the launcher again.'
        }
        if (-not (Test-Path -LiteralPath $paths.Executable)) { throw 'The Windows application host was not built.' }
        $receipt = [ordered]@{
            Schema = 1
            BuiltUtc = [DateTime]::UtcNow.ToString('o')
            RepositoryRoot = $paths.Root
            Commit = "$commit"
            Output = $paths.Output
            Executable = $paths.Executable
            ProductVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo((Join-Path $paths.Output 'OpticalSystemDesign.App.dll')).ProductVersion
            Samples = $samples.Samples
            Windows = $samples.Windows
            Inputs = $inputs
            Files = @(Get-LocalDesktopPayload $paths.Output)
        }
        $temporary = $paths.Receipt + '.tmp'
        [IO.File]::WriteAllText($temporary, ($receipt | ConvertTo-Json -Depth 8), (New-Object Text.UTF8Encoding $false))
        Move-Item -LiteralPath $temporary -Destination $paths.Receipt -Force
        Remove-Item -LiteralPath $paths.Pending
}

try {
    $null = New-Item -ItemType Directory -Path (Split-Path $paths.Receipt -Parent) -Force
    Invoke-WithLocalDesktopLock $paths.Lock {
        $rebuilt = $false
        if ($Action -eq 'Build') {
            Build-LocalDesktop (Get-LocalDesktopInputs $paths) ([bool]$Restore)
            $rebuilt = $true
            $verified = Assert-LocalDesktopReceipt $paths
        }
        elseif ($Action -in @('Start', 'Prepare')) {
            $prepared = Invoke-LocalDesktopPreparation $paths { param($inputs, $restoreDependencies) Build-LocalDesktop $inputs $restoreDependencies }
            $rebuilt = $prepared.Rebuilt
            $verified = $prepared.Receipt
        }
        else {
            $verified = Assert-LocalDesktopReceipt $paths
            if (-not $verified.PSObject.Properties['Inputs'] -or $verified.Inputs.Sha256 -ne (Get-LocalDesktopInputs $paths).Sha256) {
                throw 'Source differs from the successful build. Run the launcher to rebuild before starting.'
            }
        }
        $alreadyRunning = $false
        if ($Action -eq 'Start') {
            foreach ($process in @(Get-Process -Name 'OpticalSystemDesign.App' -ErrorAction SilentlyContinue)) {
                if (-not $process.Path -or $process.Path -ne $paths.Executable) {
                    throw "Another application build is still running (PID $($process.Id)). Save and close it before using the unified launcher."
                }
                $alreadyRunning = $true
            }
            if (-not $alreadyRunning) {
                Start-Process -FilePath $paths.Executable -WorkingDirectory $paths.Output | Out-Null
            }
        }
        [pscustomobject]@{
            Action = $Action; RepositoryRoot = $paths.Root; Executable = $verified.Executable
            ProductVersion = $verified.ProductVersion; BuiltUtc = $verified.BuiltUtc
            Samples = $verified.Samples; Windows = $verified.Windows; AlreadyRunning = $alreadyRunning; Rebuilt = $rebuilt
        } | ConvertTo-Json
    }
}
catch {
    if ($ShowErrors) {
        Add-Type -AssemblyName System.Windows.Forms
        [Windows.Forms.MessageBox]::Show($_.Exception.Message, 'Optical System Design') | Out-Null
    }
    throw
}

#requires -Version 5.1
param(
    [Parameter(Mandatory = $true)][string]$WorkspaceDirectory,
    [switch]$UpdateShortcuts,
    [switch]$RegisterFileAssociation
)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib/local-desktop.ps1')
$paths = Get-LocalDesktopPaths (Split-Path $PSScriptRoot -Parent)
$null = Assert-LocalDesktopReceipt $paths
$workspace = [IO.Path]::GetFullPath($WorkspaceDirectory)
$stateDirectory = Join-Path $workspace '.opticalsystem-local'
$null = New-Item -ItemType Directory -Path $stateDirectory -Force
$config = Join-Path $stateDirectory 'active.json'
$script = Join-Path $paths.Root 'scripts/local-desktop.ps1'
[IO.File]::WriteAllText($config, (@{ Script = $script; RepositoryRoot = $paths.Root; Output = $paths.Output } | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
$configLiteral = $config.Replace("'", "''")
$start = @'
#requires -Version 5.1
param([switch]$VerifyOnly)
$ErrorActionPreference = 'Stop'
$active = Get-Content -LiteralPath '__CONFIG__' -Raw -Encoding UTF8 | ConvertFrom-Json
$action = if ($VerifyOnly) { 'Verify' } else { 'Start' }
& $active.Script -Action $action -ShowErrors:(-not $VerifyOnly)
'@.Replace('__CONFIG__', $configLiteral)
$build = @'
#requires -Version 5.1
param([switch]$Restore)
$ErrorActionPreference = 'Stop'
$active = Get-Content -LiteralPath '__CONFIG__' -Raw -Encoding UTF8 | ConvertFrom-Json
& $active.Script -Action Build -Restore:$Restore
'@.Replace('__CONFIG__', $configLiteral)
$startPath = Join-Path $workspace 'Start-OpticalSystemDesign.ps1'
$buildPath = Join-Path $workspace 'Build-OpticalSystemDesign.ps1'
[IO.File]::WriteAllText($startPath, $start, (New-Object Text.UTF8Encoding $false))
[IO.File]::WriteAllText($buildPath, $build, (New-Object Text.UTF8Encoding $false))

if ($UpdateShortcuts) {
    $shell = New-Object -ComObject WScript.Shell
    $desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'Optical System Design.lnk'
    $programs = Join-Path ([Environment]::GetFolderPath('Programs')) 'S.T.A.R. Labs/Optical System Design/Optical System Design.lnk'
    $backups = Join-Path $stateDirectory ('shortcuts-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ'))
    $null = New-Item -ItemType Directory -Path $backups
    $ledger = @()
    $ordinal = 0
    foreach ($shortcut in @($desktop, $programs)) {
        $ordinal++
        $existed = Test-Path -LiteralPath $shortcut
        if ($existed) { Copy-Item -LiteralPath $shortcut -Destination (Join-Path $backups "$ordinal.lnk") }
        $null = New-Item -ItemType Directory -Path (Split-Path $shortcut -Parent) -Force
        $link = $shell.CreateShortcut($shortcut)
        $ledger += [pscustomobject]@{ Path = $shortcut; Existed = $existed; PreviousTarget = $link.TargetPath; Backup = "$ordinal.lnk" }
        $link.TargetPath = Join-Path $env:SystemRoot 'System32/WindowsPowerShell/v1.0/powershell.exe'
        $link.Arguments = '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "' + $startPath + '"'
        $link.WorkingDirectory = $workspace
        $link.IconLocation = $paths.Executable + ',0'
        $link.Description = 'Optical System Design - verified local Release build'
        $link.Save()
    }
    [IO.File]::WriteAllText((Join-Path $backups 'shortcuts.json'), ($ledger | ConvertTo-Json), (New-Object Text.UTF8Encoding $false))
}
if ($RegisterFileAssociation) {
    $keys = @('Software\Classes\.staropt', 'Software\Classes\STARLabs.OpticalSystemDesign.Project')
    $backupDirectory = Join-Path $stateDirectory ('associations-' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ'))
    $null = New-Item -ItemType Directory -Path $backupDirectory
    $ordinal = 0
    foreach ($key in $keys) {
        $ordinal++
        if (Test-Path -LiteralPath ('HKCU:\' + $key)) {
            & reg.exe export ('HKCU\' + $key) (Join-Path $backupDirectory "$ordinal.reg") /y | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'Could not back up the existing project file association.' }
        }
    }
    # This existing maintenance command returns before creating the desktop UI.
    $registration = Start-Process -FilePath $paths.Executable -ArgumentList '--register-file-associations' -WorkingDirectory $paths.Output -WindowStyle Hidden -PassThru -Wait
    if ($registration.ExitCode -ne 0) { throw "Project file registration failed ($($registration.ExitCode))." }
    $commandKey = 'HKCU:\Software\Classes\STARLabs.OpticalSystemDesign.Project\shell\open\command'
    $expectedCommand = '"' + $paths.Executable + '" "%1"'
    if ((Get-Item -LiteralPath $commandKey).GetValue('') -ne $expectedCommand) { throw 'Project file association did not select the active build.' }
}
[pscustomobject]@{ Build = $buildPath; Start = $startPath; Config = $config; Output = $paths.Output; ShortcutsUpdated = [bool]$UpdateShortcuts; FileAssociationUpdated = [bool]$RegisterFileAssociation } | ConvertTo-Json

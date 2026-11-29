# Fingerprint product sources, referenced projects, resources and build metadata.
# Output trees and verification reports are not compilation inputs.
$localFingerprintSource = Join-Path $PSScriptRoot 'LocalDesktopFingerprint.cs'
if (-not ('OpticalSystemDesign.LocalTools.BuildFingerprint' -as [type])) { Add-Type -Path $localFingerprintSource }
function Get-LocalDesktopInputs($Paths) {
    $files = @{}
    $projects = @{}
    $ignored = @('bin', 'obj', '.git', '.vs', '.idea', '.tmp', 'artifacts', 'TestResults', 'node_modules', '.avalonia-build-tasks')
    function Add-InputFile([string]$Path) {
        $item = Get-Item -LiteralPath $Path -ErrorAction SilentlyContinue
        if ($item -and -not $item.PSIsContainer) { $files[$item.FullName] = $true }
    }
    function Add-InputTree([string]$Directory) {
        foreach ($item in Get-ChildItem -LiteralPath $Directory -Force) {
            if ($item.PSIsContainer) {
                if ($ignored -notcontains $item.Name) { Add-InputTree $item.FullName }
            }
            else { $files[$item.FullName] = $true }
        }
    }
    function Add-ExternalInput([string]$Directory, [string]$Specification) {
        if ($Specification.Contains('$(')) { throw "Cannot fingerprint an unevaluated external build input: $Specification" }
        if (-not $Specification.StartsWith('..') -and -not [IO.Path]::IsPathRooted($Specification)) { return }
        $spec = $Specification.Replace('\', '/')
        $wildcard = $spec.IndexOfAny([char[]]'*?')
        if ($wildcard -lt 0) { Add-InputFile ([IO.Path]::GetFullPath((Join-Path $Directory $spec))); return }
        $separator = $spec.LastIndexOf('/', $wildcard)
        $anchor = [IO.Path]::GetFullPath((Join-Path $Directory $spec.Substring(0, $separator + 1)))
        $absolute = $anchor.Replace('\', '/').TrimEnd('/') + '/' + $spec.Substring($separator + 1)
        if (-not (Test-Path -LiteralPath $anchor)) { return }
        $pattern = '^' + [regex]::Escape($absolute).Replace('\*\*/', '(.*/)?').Replace('\*\*', '.*').Replace('\*', '[^/]*').Replace('\?', '[^/]') + '$'
        foreach ($item in Get-ChildItem -LiteralPath $anchor -Recurse -File) {
            if ($item.FullName.Replace('\', '/') -match $pattern) { Add-InputFile $item.FullName }
        }
    }
    function Add-InputProject([string]$Project) {
        $full = [IO.Path]::GetFullPath($Project)
        if ($projects.ContainsKey($full)) { return }
        $projects[$full] = $true
        $directory = Split-Path $full -Parent
        Add-InputTree $directory
        [xml]$xml = Get-Content -LiteralPath $full -Raw -Encoding UTF8
        foreach ($reference in $xml.SelectNodes("//*[local-name()='ProjectReference'][@Include]")) {
            if ($reference.Include.Contains('$(')) { throw 'Cannot fingerprint an unevaluated project reference.' }
            Add-InputProject (Join-Path $directory $reference.Include)
        }
        foreach ($item in $xml.SelectNodes("//*[@Include and (local-name()='Compile' or local-name()='Content' or local-name()='EmbeddedResource' or local-name()='AvaloniaResource' or local-name()='AdditionalFiles' or local-name()='None')]")) {
            foreach ($specification in $item.Include.Split(';')) { Add-ExternalInput $directory $specification }
        }
        $ancestor = $directory
        while ($ancestor -and $ancestor.StartsWith($Paths.Root, [StringComparison]::OrdinalIgnoreCase)) {
            foreach ($item in Get-ChildItem -LiteralPath $ancestor -File -Force) {
                if ($item.Extension -in @('.props', '.targets') -or $item.Name -in @('global.json', 'NuGet.Config', '.editorconfig')) { Add-InputFile $item.FullName }
            }
            if ($ancestor -eq $Paths.Root) { break }
            $ancestor = Split-Path $ancestor -Parent
        }
    }
    Add-InputProject (Join-Path $Paths.Root 'src/OpticalSystemDesign.App/OpticalSystemDesign.App.csproj')
    $names = [string[]]@($files.Keys)
    $hashes = [OpticalSystemDesign.LocalTools.BuildFingerprint]::Compute($Paths.Root, $names)
    [pscustomobject]@{
        Version = 1; Sha256 = $hashes[0]; DependenciesSha256 = $hashes[1]
        FileCount = $names.Count; ProjectCount = $projects.Count
    }
}

function Invoke-LocalDesktopPreparation($Paths, [scriptblock]$Builder,
    [scriptblock]$Verifier = { param($p) Assert-LocalDesktopReceipt $p }) {
    $inputs = Get-LocalDesktopInputs $Paths
    $rebuild = $true
    $restore = $true
    try {
        $receipt = & $Verifier $Paths
        if ($receipt.PSObject.Properties['Inputs']) {
            $rebuild = $receipt.Inputs.Version -ne $inputs.Version -or $receipt.Inputs.Sha256 -ne $inputs.Sha256
            $restore = $receipt.Inputs.DependenciesSha256 -ne $inputs.DependenciesSha256
        }
    }
    catch { Write-Host ('Local build needs renewal: ' + $_.Exception.Message) }
    if ($rebuild) {
        Write-Host 'Source or build inputs changed. Building the active Release output...'
        & $Builder $inputs $restore | Out-Host
    }
    $receipt = & $Verifier $Paths
    $current = Get-LocalDesktopInputs $Paths
    if (-not $receipt.PSObject.Properties['Inputs'] -or $receipt.Inputs.Sha256 -ne $current.Sha256) {
        throw 'Source changed during preparation. No application was started; run the launcher again.'
    }
    [pscustomobject]@{ Receipt = $receipt; Rebuilt = $rebuild }
}

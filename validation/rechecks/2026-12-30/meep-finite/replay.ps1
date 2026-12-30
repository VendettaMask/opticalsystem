#requires -Version 7.0
param([switch]$Magnetic, [switch]$Pillar, [switch]$GrazingBand)
$ErrorActionPreference = 'Stop'
if (@($Magnetic, $Pillar, $GrazingBand).Where({ $_ }).Count -gt 1) {throw 'Choose one comparison per run.'}
$inputDir = if ($Magnetic -or $Pillar -or $GrazingBand) {Join-Path $PSScriptRoot '../meep-sources'} else {$PSScriptRoot}
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/meep-check-$([guid]::NewGuid().ToString('N'))"
[void][IO.Directory]::CreateDirectory($work)
@'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <OutputType>Exe</OutputType>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <RestorePackagesWithLockFile>false</RestorePackagesWithLockFile>
  </PropertyGroup>
  <ItemGroup>
    <Compile Include="../../labs/MicroOptics/Nano*.cs" />
    <Compile Include="../../labs/MicroOptics/MicroOpticsExamples.cs" />
    <Compile Include="../../labs/MicroOptics/GratingDesign.cs" />
    <Compile Include="../../labs/MicroOptics/Rcwa*.cs" />
    <Compile Include="../../src/OpticalSystemDesign.Application/Services/BoundedApplicationFile.cs" />
    <Compile Include="../../src/OpticalSystemDesign.Core/FileIO/BoundedFile.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $work 'Probe.csproj')
$program = if ($Pillar) {Join-Path $inputDir 'Pillar.cs'}
elseif ($GrazingBand) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../micro-meep/Oblique.cs') -Destination $work
    Join-Path $inputDir 'Grazing.cs'
}
else {Join-Path $PSScriptRoot 'Compare.cs'}
Copy-Item -LiteralPath $program -Destination $work
foreach ($line in Get-Content -LiteralPath (Join-Path $inputDir 'inputs.sha256')) {
    $hash, $file = $line -split '  '
    $path = Join-Path $inputDir $file
    if ($file.EndsWith('.gz')) { $digest = (Get-FileHash -LiteralPath $path).Hash }
    else {
        $normalized = [IO.File]::ReadAllText($path).Replace("`r`n", "`n")
        $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($normalized)))
    }
    if ($digest -ne $hash) { throw "Meep reference mismatch: $file" }
}
$source = if ($Magnetic) {'magnetic'} else {'electric'}
dotnet run --project (Join-Path $work 'Probe.csproj') -c Release -- $inputDir $source
if ($LASTEXITCODE) { throw 'Meep comparison failed' }

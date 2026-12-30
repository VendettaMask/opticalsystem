#requires -Version 7.0
param(
    [switch]$AirOnly, [switch]$Normal, [switch]$NormalFlux, [string[]]$Oblique,
    [switch]$Grating, [switch]$Glancing, [switch]$Native, [switch]$Fields,
    [switch]$Phasor, [switch]$Ridge, [switch]$Grazing, [switch]$Trace,
    [switch]$Material, [switch]$Pulse, [switch]$Width, [switch]$Bandwidth,
    [switch]$Combined, [switch]$Attenuation, [switch]$GlancingMesh, [switch]$LongPulse,
    [switch]$GlancingSpectrum, [switch]$FieldDemo, [switch]$LongBand
)
$ErrorActionPreference = 'Stop'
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
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Compare.cs') -Destination $work
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Oblique.cs') -Destination $work
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'NormalFlux.cs') -Destination $work
$reference = Join-Path $PSScriptRoot '../../2026-12-20/micro-bloch-grid/meep.csv'
$expected = '7a4e32fdc0e9089002d3efdd701bb0d7bc91ec9b45f46e9ae4073b3b2d2ba324'
$mode = $AirOnly.IsPresent.ToString()
if (@(
    $AirOnly, $Normal, $NormalFlux, [bool]$Oblique, $Grating, $Glancing,
    $Native, $Fields, $Phasor, $Ridge, $Grazing, $Trace,
    $Material, $Pulse, $Width, $Bandwidth, $Combined, $Attenuation,
    $GlancingMesh, $LongPulse, $GlancingSpectrum, $FieldDemo, $LongBand
).Where({ $_ }).Count -gt 1) {
    throw 'Choose one comparison at a time.'
}
if ($NormalFlux) { $Normal = $true }
if ($Normal) {
    $reference = Join-Path $PSScriptRoot '../../2026-12-18/micro-spectrum/s4-meep/comparison.csv'
    $expected = 'dd7fc1e1d1cc6ff795da29f4c549e65b66b8b27fbd62fcd2230d874288c28c42'
    $mode = if ($NormalFlux) { 'plane' } else { 'normal' }
}
if ($Oblique) {
    $reference = Join-Path $PSScriptRoot '../../2026-12-18/micro-fdtd-oblique-repair/comparison.csv'
    $expected = '35959581f8fc93aaeb16a16fe5228f4636b088aa71bd0d1b2c0b99aa95816621'
    $mode = 'oblique'
}
if ($Grating) { $mode = 'grating' }
if ($Glancing) { $mode = 'glancing' }
if ($Native) {
    $reference = Join-Path $PSScriptRoot 'native/meep.csv'
    $expected = 'efc00a753ee39afe54e6590fcb359b2ee4cc4dbf9e08f5c0edb510d46c30aec2'
    $mode = 'native'
}
if ($Fields) {
    $reference = Join-Path $PSScriptRoot 'native/fields.csv'
    $expected = '1f2cfa7fe5ca4bc65fddfa4e4c2555384e1f18c7e854f807793a9eadd520c75e'
    $mode = 'fields'
}
if ($Phasor) {
    $reference = Join-Path $PSScriptRoot 'native/phasor.csv'
    $expected = 'eec0d9b605d6bbf79ad4a379f636ca0313d242246c9e56452b092a2e2070c20f'
    $mode = 'phasor'
}
if ($Ridge) {
    $reference = Join-Path $PSScriptRoot 'native/ridge.csv'
    $expected = '1189da724f59699c3da5634ce335c13e50a688ff8b8ee72e4525293c7c089a0a'
    $mode = 'ridge'
}
if ($Pulse) {
    $reference = Join-Path $PSScriptRoot 'native/pulse.csv'
    $expected = 'c21595836ef18378adbb6cb9c90012b873efd3fcaece864b6f67efd2cd60a7bc'
    $mode = 'pulse'
}
if ($LongBand) {
    $reference = Join-Path $PSScriptRoot '../meep-sources/long.csv'
    $expected = '5b0d4a4f93f56dde1b9ee9d780f9a413c4ec3d9bffd56a65bb4b5f02a01575c3'
    $mode = 'long'
}
if ($LongPulse) {
    $reference = Join-Path $PSScriptRoot 'native/long.csv'
    $expected = 'e0b8a69f213fed9bfada3e15d0de2e1d7c3a893eee8e752d30f6118e8d909ea5'
    $mode = 'long'
}
if ($Width) {
    $reference = Join-Path $PSScriptRoot 'native/width.csv'
    $expected = 'fe64894900a1f897016d5ba6619e3a43199db7a02c6ebe3708c9d37ca285467e'
    $mode = 'width'
}
if ($Bandwidth) { $mode = 'bandwidth' }
if ($Combined) { $mode = 'combined' }
if ($Attenuation) { $mode = 'attenuation' }
if ($GlancingMesh) { $mode = 'glancing-mesh' }
if ($GlancingSpectrum) { $mode = 'glancing-spectrum' }
if ($FieldDemo) { $mode = 'field-demo' }
if ($Material) {
    $reference = Join-Path $PSScriptRoot 'native/material.csv'
    $expected = '4ef8ff413f1636ecfca359f7c870548f19b18f1c33d16d17b09a0258243e24ab'
    $mode = 'material'
}
if ($Trace) {
    $reference = Join-Path $PSScriptRoot 'native/trace.csv'
    $expected = 'a89526568e4967b0a128f9e3ada9343b7e21bcd6e4d15eeb5b18830b21ad98e3'
    $mode = 'trace'
}
if ($Grazing) {
    $reference = Join-Path $PSScriptRoot 'native/grazing.csv'
    $expected = '0a450cd35ff50afc01735d69902a20460a3314112ba1d04f9009ad0f12844a28'
    $mode = 'grazing'
}
$normalized = [IO.File]::ReadAllText($reference).Replace("`r`n", "`n")
$hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($normalized)))
if ($hash -ne $expected) { throw 'Native Meep reference checksum mismatch' }
dotnet run --project (Join-Path $work 'Probe.csproj') -c Release -- $reference $mode @Oblique
if ($LASTEXITCODE) { throw "Meep comparison failed ($LASTEXITCODE)" }

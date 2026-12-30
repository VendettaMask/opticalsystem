#requires -Version 7.0
param(
    [ValidateSet(568,573,574)][int[]]$Nm = @(568,573,574),
    [ValidateSet('ref','nv')][string[]]$Form = @('ref','nv'),
    [switch]$High
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/s4-comparison-$([guid]::NewGuid().ToString('N'))"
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
    <Compile Include="../../labs/MicroOptics/GratingDesign.cs" />
    <Compile Include="../../labs/MicroOptics/Rcwa*.cs" />
    <Compile Include="../../src/OpticalSystemDesign.Application/Services/BoundedApplicationFile.cs" />
    <Compile Include="../../src/OpticalSystemDesign.Core/FileIO/BoundedFile.cs" />
  </ItemGroup>
</Project>
'@ | Set-Content -LiteralPath (Join-Path $work 'Replay.csproj')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Compare.cs') -Destination $work
$cases = foreach ($wave in $Nm) {
    $orders = if ($High) { if ($wave -eq 574) { 13 } else { 15 } } else { 5,9 }
    foreach ($order in $orders) {
        foreach ($method in $Form) { "$order/$wave/$method" }
    }
}
dotnet run --project (Join-Path $work 'Replay.csproj') -c Release -- @cases
if ($LASTEXITCODE) { throw "Managed probe failed ($LASTEXITCODE)" }

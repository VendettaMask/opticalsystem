#requires -Version 7.0
param(
    [ValidateSet(568,573,574)][int[]]$Nm = @(568,573,574),
    [switch]$High
)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path (Join-Path $PSScriptRoot '../../../..')).Path
$work = Join-Path $root "artifacts/s4-rcwa-$([guid]::NewGuid().ToString('N'))"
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
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Run.cs') -Destination $work
dotnet build (Join-Path $work 'Replay.csproj') -c Release --nologo | Out-Host
if ($LASTEXITCODE) { throw "Build failed ($LASTEXITCODE)" }
'nm,highest,form,order,pT,pR,sT,sR,rawValid,pSpread,sSpread,cross,powerValid,accepted'
foreach ($wave in $Nm) {
    $order = if (!$High) { 9 } elseif ($wave -eq 574) { 13 } else { 15 }
    dotnet (Join-Path $work 'bin/Release/net10.0/Replay.dll') $wave $order
    if ($LASTEXITCODE) { throw "RCWA failed ($wave/$order)" }
}

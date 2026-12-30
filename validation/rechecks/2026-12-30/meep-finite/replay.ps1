#requires -Version 7.0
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
foreach ($line in Get-Content -LiteralPath (Join-Path $PSScriptRoot 'inputs.sha256')) {
    $hash, $file = $line -split '  '
    $normalized = [IO.File]::ReadAllText((Join-Path $PSScriptRoot $file)).Replace("`r`n", "`n")
    $digest = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($normalized)))
    if ($digest -ne $hash) { throw "Meep reference mismatch: $file" }
}
dotnet run --project (Join-Path $work 'Probe.csproj') -c Release -- $PSScriptRoot
if ($LASTEXITCODE) { throw 'Finite FDTD comparison failed' }

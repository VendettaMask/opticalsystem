"""Build a temporary, isolated Core executable with a switchable emission transform."""
from pathlib import Path
base=Path(__file__).resolve().parent
here=base.parent
repo=here.parents[3]
core=repo/'src/OpticalSystemDesign.Core'
(base/'obj').mkdir(exist_ok=True)
project=(core/'OpticalSystemDesign.Core.csproj').read_text(encoding='utf-8-sig')
project=project.replace('Include="../../third_party','Include="../../../../../third_party').replace('Include="Materials/Data','Include="../../../../../src/OpticalSystemDesign.Core/Materials/Data')
project=project.replace('<TargetFramework>', '''<EnableDefaultCompileItems>false</EnableDefaultCompileItems>
    <OutputType>Exe</OutputType><NuGetAudit>false</NuGetAudit>
    <CorePath>../../../../../src/OpticalSystemDesign.Core</CorePath>
    <TargetFramework>''')
project=project.replace('</Project>','''<ItemGroup>
    <Compile Include="$(CorePath)/**/*.cs" Exclude="$(CorePath)/bin/**;$(CorePath)/obj/**;$(CorePath)/NonSequential/NonSequentialTracingEngine.cs" />
    <Compile Include="Program.cs;obj/ProbeEngine.cs" />
  </ItemGroup>
</Project>''')
(base/'Probe.csproj').write_text(project)
engine=(core/'NonSequential/NonSequentialTracingEngine.cs').read_text(encoding='utf-8-sig')
# Exercise only the two explicitly isolated switches; leave all other tracing logic in Core.
engine=engine.replace('var origin = random is NonSequentialSobolSource sobol', 'var origin = TestVariant.Enabled && random is NonSequentialSobolSource sobol')
engine=engine.replace('lambertian is { ForceReflection: true } && state.SobolIndex', 'TestVariant.Stratified && lambertian is { ForceReflection: true } && state.SobolIndex')
assert engine.count('TestVariant.Enabled')==1 and engine.count('TestVariant.Stratified')==1
(base/'obj/ProbeEngine.cs').write_text(engine)

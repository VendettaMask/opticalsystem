from pathlib import Path
import json,hashlib,shutil,re
wd=Path(__file__).resolve().parent
parent=wd.parent
src=parent/'bin/split-build'
folder=wd/'bin'
core='OpticalSystemDesign.Core'
tracer=Path('src')/core/'NonSequential/NonSequentialTracingEngine.cs'
def digest(b):return hashlib.sha256(b).hexdigest().upper()
build=json.loads((parent/'build.json').read_bytes())
t=(src/tracer).read_bytes()
assert digest(t)==build['splitTracer']
i=t.index(b'        // Preserve launch')
j=t.index(b'        Dictionary<int, NonSequentialSobolSource>? gratingStreams')
base=t[:i]+b'        var random = new Random(settings.RandomSeed);\r\n'+t[j:]
base=base.replace(b'GenerateSourceRays(document, request, settings, emission)',b'GenerateSourceRays(document, request, settings, random)')
assert digest(base)==build['baselineTracer']
folder.mkdir(exist_ok=True)
for f in ['src','third_party']:
    shutil.copytree(src/f,folder/f,dirs_exist_ok=True,ignore=shutil.ignore_patterns('bin','obj'))
v=t.decode().replace('        var random = settings.TraceSurfaceScattering ?', '        var random = request.StratifyVolumeEmission ?')
v=v.replace('    internal NonSequentialTraceWork? Work', '    public bool StratifyVolumeEmission { get; init; }\n    internal NonSequentialTraceWork? Work')
v=v.replace('            var order = file?.Order(count, settings.RandomSeed);','''            StratifiedVolume? stratified = null;
            if (request.StratifyVolumeEmission)
            {
                if (source is not SourceVolumeRectangleParameters || sobol != null)
                    throw new NotSupportedException("Stratification requires non-Sobol rectangular volume sources.");
                emissionRandom = stratified = new StratifiedVolume(random,count,source.WavelengthNumber == 0);
            }
            var order = file?.Order(count, settings.RandomSeed);''')
v=v.replace('                sobol?.BeginRay(index);','                stratified?.Begin(index);\n                sobol?.BeginRay(index);')
assert v.count('request.StratifyVolumeEmission')==2
(folder/tracer).write_bytes(v.encode())
shutil.copyfile(wd/'StratifiedVolume.cs',folder/tracer.parent/'StratifiedVolume.cs')
host=folder/'host'
host.mkdir(exist_ok=True)
old=parent/'bin/harness'
text=(old/'Program.cs').read_text(encoding='utf-8-sig')
text=text.replace('{Progress=work}', '{Progress=work,StratifyVolumeEmission=Environment.GetEnvironmentVariable("STRATA")=="1"}')
assert text.count('StratifyVolumeEmission')==1
(host/'Program.cs').write_text(text)
project=(old/'Full.csproj').read_text(encoding='utf-8-sig')
project=re.sub(r'(?<=Include=")[^"]*OpticalSystemDesign[.]Core[.]dll','../src/OpticalSystemDesign.Core/bin/Release/net10.0/OpticalSystemDesign.Core.dll',project)
assert '../src/' in project
(host/'Full.csproj').write_text(project)
print('baseline',digest(base),'trial',digest(v.encode()))

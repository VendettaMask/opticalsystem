"""Generate the temporary Sobol comparison build without editing the product sources."""
from pathlib import Path
base=Path(__file__).resolve().parent
nsc=base.parents[4]/'src/OpticalSystemDesign.Core/NonSequential'
(base/'obj').mkdir(exist_ok=True)
project=(base/'Probe.csproj').read_text(encoding='utf-8-sig')
project=project.replace('$(CorePath)/obj/**','$(CorePath)/obj/**;$(CorePath)/NonSequential/NonSequentialSobolSource.cs')
project=project.replace('Program.cs;Compare.cs;Waves.cs','obj/Sobol.cs;obj/Trial.cs')
old=(nsc/'NonSequentialSobolSource.cs').read_text(encoding='utf-8-sig')
line='height * (Coordinate(Chord, 2) - .5)'
assert old.count(line)==1
old=old.replace(line,'height * (Coordinate(RectVariant.Enabled ? Chord : Directions[2], 2) - .5)')
(base/'obj/Sobol.cs').write_text(old,encoding='utf-8')
(base/'obj/Trial.cs').write_text((base/'Trial.cs').read_text(encoding='utf-8'),encoding='utf-8')
(base/'Rect.csproj').write_text(project,encoding='utf-8')

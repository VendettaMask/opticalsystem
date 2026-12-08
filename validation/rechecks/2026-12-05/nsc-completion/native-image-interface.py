import json
from pathlib import Path
import sys
repo=Path(sys.argv[1]);output=Path(sys.argv[2]);output.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
from System.Reflection import Assembly
from System import Enum
assembly=Assembly.LoadFrom(str(DEFAULT_ZEMAX_DIRECTORY/'ZOSAPI_Interfaces.dll'))
types=[t for t in assembly.GetTypes() if 'ImageSimulation' in t.Name or 'Wavelength' in t.Name
       or t.IsEnum and (t.Name.startswith('IS') or t.Name in ('SampleSizes','Rotations','ReferenceGia'))]
metadata={}
for t in types:
    if t.IsEnum:metadata[t.FullName]=[str(v) for v in Enum.GetValues(t)]
    elif t.IsInterface:metadata[t.FullName]=[dict(name=p.Name,type=p.PropertyType.FullName,writable=p.CanWrite) for p in t.GetProperties()]
(output/'native-image-interface.json').write_text(json.dumps(metadata,indent=2),encoding='utf8')
methods={t.FullName:[str(m) for m in t.GetMethods() if not m.Name.startswith(('get_','set_'))]
         for t in types if t.IsInterface and 'Wavelength' in t.Name}
(output/'native-wavelength-methods.json').write_text(json.dumps(methods,indent=2),encoding='utf8')
print('Captured image settings API metadata')

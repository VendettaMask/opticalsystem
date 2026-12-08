"""Inspect installed native property interfaces; never modify input originals or run rays."""
from pathlib import Path
import json
import sys
import shutil
import tempfile

repo = Path(sys.argv[1])
sys.path.insert(0, str(repo / 'tools/zemax_parity'))
from zosapi_export import load_zosapi, DEFAULT_ZEMAX_DIRECTORY
from System.Reflection import Assembly

api = load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
assembly = Assembly.LoadFrom(str(DEFAULT_ZEMAX_DIRECTORY / 'ZOSAPI_Interfaces.dll'))
interfaces = {}
for t in assembly.GetTypes():
    if t.Namespace and t.Namespace.startswith('ZOSAPI.Editors.NCE') and t.IsInterface:
        properties = [p.Name for p in t.GetProperties()]
        if any(any(key in p for key in ('Ignore', 'Split', 'Scatter', 'Trace', 'Interpolat')) for p in properties):
            interfaces[t.FullName] = properties
(Path(sys.argv[2]) / 'native-type-interfaces.json').write_text(json.dumps(interfaces, indent=2), encoding='utf8')
for name, properties in interfaces.items():
    print(name, properties)

if '--capture' in sys.argv:
    type_interface = assembly.GetType('ZOSAPI.Editors.NCE.INCETypeData')
    app = api.ZOSAPI_Connection().CreateNewApplication()
    if app is None:
        raise RuntimeError('Independent native API server unavailable')
    try:
        if not app.IsValidLicenseForAPI:
            raise RuntimeError('Independent native API license unavailable')
        app.ShowChangesInUI = False
        inputs = [
            ('Coherence Interference and Diffraction/Interference Example 2- A Mach-Zehnder Interferometer.ZMX',4),
            ('Diffractives/Diffraction grating multiple orders.zmx',2),
            ('LightningTrace/Lightning Trace Demonstration 1.ZMX',3)]
        output = Path(sys.argv[2])
        results=[]
        with tempfile.TemporaryDirectory(prefix='nsc-properties-') as scratch:
            for relative,number in inputs:
                copied=Path(scratch)/Path(relative).name
                shutil.copyfile(repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'/relative,copied)
                system=app.PrimarySystem
                if not system.LoadFile(str(copied),False):
                    raise RuntimeError('Cannot read native property fixture')
                obj=system.NCE.GetObjectAt(number)
                values={}
                for prop in type_interface.GetProperties():
                    try:values[prop.Name]=str(prop.GetValue(obj.TypeData))
                    except Exception as e:values[prop.Name]='ERROR: '+str(e)
                results.append({'file':relative,'object':number,'type':str(obj.Type),'properties':values})
                if number != 4:continue
                def rows(path):
                    text=path.read_text(encoding='utf-16')
                    current=0;found=[]
                    for line in text.splitlines():
                        tokens=line.split()
                        if not tokens:continue
                        if tokens[0]=='NSOH':current+=1
                        if current==number and tokens[0]=='NSCS':found.append(' '.join(tokens))
                    return found
                baseline=output/'native-properties-baseline.zmx'
                system.SaveAs(str(baseline))
                before=rows(baseline)
                controls=[]
                for name in ('UseGlobalXYZRotationOrder','ConvertImportedFilesToZOF','UseConsiderIgnoreWhenSplitting','FastRayTrace','UseFastApproximateRayTrace','ObjectIsADetector','UsePixelInterpolation','NormalizeCoherentPower','RecordSpectralData'):
                    original=getattr(obj.TypeData,name)
                    try:
                        setattr(obj.TypeData,name,not bool(original))
                        saved=output/('native-property-'+name+'.zmx')
                        system.SaveAs(str(saved))
                        after=rows(saved)
                        controls.append({'property':name,'before':str(original),'removed':[r for r in before if r not in after],'added':[r for r in after if r not in before]})
                    finally:setattr(obj.TypeData,name,original)
                (output/'native-property-controls.json').write_text(json.dumps(controls,indent=2),encoding='utf8')
                baseline_text=baseline.read_text(encoding='utf-16')
                changed=[];current=0
                for line in baseline_text.splitlines():
                    tokens=line.split()
                    if tokens and tokens[0]=='NSOH':current+=1
                    if current==number and tokens[:2]==['NSCS','4']:
                        tokens[8]='0';line='  '+' '.join(tokens)
                    changed.append(line)
                raw_control=output/'native-analytic-lens-trace-preference-0.zmx'
                raw_control.write_text('\n'.join(changed)+'\n',encoding='utf-16')
                system.LoadFile(str(raw_control),False)
                after={}
                for prop in type_interface.GetProperties():
                    try:after[prop.Name]=str(prop.GetValue(system.NCE.GetObjectAt(number).TypeData))
                    except Exception as e:after[prop.Name]='ERROR: '+str(e)
                (output/'native-analytic-lens-preference-control.json').write_text(json.dumps({
                    'file':relative,'object':number,'before':values,'after':after,
                    'differences':{key:[values[key],after.get(key)] for key in values if values[key]!=after.get(key)},
                    'scope':'Native property equivalence for the analytic lens; no numerical ray certification.'},indent=2),encoding='utf8')
        (output/'native-property-values.json').write_text(json.dumps(results,indent=2),encoding='utf8')
        print('Read-only property captures and isolated boolean controls complete; no ray trace.')
    finally:
        app.CloseApplication()

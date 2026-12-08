"""Read native contracts in an owned, invisible standalone API session."""
import hashlib
import json
from pathlib import Path
import shutil
import sys
import tempfile

repo=Path(sys.argv[1]);output=Path(sys.argv[2]);output.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
from System.Reflection import Assembly
assembly=Assembly.LoadFrom(str(DEFAULT_ZEMAX_DIRECTORY/'ZOSAPI_Interfaces.dll'))
app=api.ZOSAPI_Connection().CreateNewApplication()
if app is None:raise RuntimeError('Independent native API unavailable')
def save(name,value):(output/name).write_text(json.dumps(value,indent=2),encoding='utf8')
def parameters(obj,values):
    for index,value in enumerate(values,1):
        cell=obj.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(index)))
        if str(cell.DataType)=='Integer':cell.IntegerValue=int(value)
        else:cell.DoubleValue=float(value)
def primitive_properties(interface,instance):
    values={}
    for prop in interface.GetProperties():
        if prop.GetIndexParameters().Length:continue
        kind=prop.PropertyType
        if not(kind.IsPrimitive or kind.IsEnum or kind.FullName=='System.String'):continue
        try:values[prop.Name]=str(prop.GetValue(instance))
        except Exception as error:values[prop.Name]='ERROR '+str(error).splitlines()[0]
    return values
try:
    if not app.IsValidLicenseForAPI:raise RuntimeError('Native license unavailable')
    app.ShowChangesInUI=False
    system=app.PrimarySystem;system.New(False);system.MakeNonSequential();nce=system.NCE
    while nce.NumberOfObjects<3:nce.InsertNewObjectAt(nce.NumberOfObjects+1)
    source=nce.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
    for number,z in ((2,10),(3,-10)):
        detector=nce.GetObjectAt(number);detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorRectangle))
        parameters(detector,[10,10,1,1,0,0,0,0,0,1,0,-90,90,-90,90,0,0]);detector.ZPosition=z;detector.Material='ABSORB'
    results=[]
    for direction in ((0,0,0),(0,0,1),(0,0,-1),(2,1,0)):
        parameters(source,[1,1,1,1,0,*direction,0])
        values=[source.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i))).DoubleValue for i in (6,7,8)]
        trace=system.Tools.OpenNSCRayTrace()
        try:
            trace.UsePolarization=False;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
            trace.SaveRays=False;trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
            status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
        finally:trace.Close()
        hits=[]
        for number in (2,3):
            ok,power=nce.GetDetectorData(number,0,0,0.)
            hits.append(dict(number=number,ok=ok,power=power))
        results.append(dict(input=direction,resolved=values,status=status,detectors=hits))
    save('source-ray-zero-direction.json',results)

    original=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Coherence Interference and Diffraction/Interference Example 2- A Mach-Zehnder Interferometer.ZMX'
    raw=original.read_bytes();text=raw.decode('utf-16' if raw[:2]==b'\xff\xfe' else 'utf-8-sig')
    row_interface=assembly.GetType('ZOSAPI.Editors.NCE.INCERow')
    groups=[p for p in row_interface.GetProperties() if p.PropertyType.IsInterface]
    variants=[]
    with tempfile.TemporaryDirectory(prefix='nsc-contract-') as scratch:
        for slot,flag in ((7,0),(7,1),(1,3),(2,1),(4,0),(6,1),(8,0)):
            lines=[];number=0
            for line in text.splitlines():
                cells=line.split()
                if cells and cells[0]=='NSOH':number+=1
                if number==4 and cells[:2]==['NSCS','4']:
                    cells[slot+1]=str(flag);line='  '+' '.join(cells)
                lines.append(line)
            path=Path(scratch)/('variant-'+str(slot)+'-'+str(flag)+'.zmx');path.write_text('\n'.join(lines)+'\n',encoding='utf-16')
            if not system.LoadFile(str(path),False):raise RuntimeError('Native variant load failed')
            obj=system.NCE.GetObjectAt(4);state={}
            for group in groups:
                try:
                    instance=group.GetValue(obj)
                    state[group.Name]=primitive_properties(group.PropertyType,instance)
                except Exception as error:state[group.Name]={'error':str(error).splitlines()[0]}
            obj.TiltAboutX=23;obj.TiltAboutY=-17;obj.TiltAboutZ=11
            matrix=list(system.NCE.GetMatrix(4,*([0.]*12)))
            if not matrix[0]:raise RuntimeError('Native pose matrix unavailable')
            variants.append(dict(slot=slot,flag=flag,properties=state,matrix=list(matrix[1:]),
                pose=[obj.XPosition,obj.YPosition,obj.ZPosition,23,-17,11]))
    save('nsCS4-slot7-native-properties.json',dict(originalSha256=hashlib.sha256(raw).hexdigest(),variants=variants))
    print('Completed source-vector and complete row-property controls',flush=True)
finally:app.CloseApplication()

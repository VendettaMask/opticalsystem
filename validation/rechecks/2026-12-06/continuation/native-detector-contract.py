"""Owned invisible native controls: inactive polarization flags and display options."""
import json,sys,math,tempfile
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
from System.Reflection import Assembly
assembly=Assembly.LoadFrom(str(DEFAULT_ZEMAX_DIRECTORY/'ZOSAPI_Interfaces.dll'))
app=api.ZOSAPI_Connection().CreateNewApplication();records=[]
def pars(obj,values):
    for i,v in enumerate(values,1):
        c=obj.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
        if str(c.DataType)=='Integer':c.IntegerValue=int(v)
        else:c.DoubleValue=float(v)
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False;s=app.PrimarySystem;s.New(False);s.MakeNonSequential();n=s.NCE
    while n.NumberOfObjects<2:n.InsertNewObjectAt(n.NumberOfObjects+1)
    source=n.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
    k=[.12,.06,1.];length=math.sqrt(sum(v*v for v in k));k=[v/length for v in k]
    pars(source,[1,1,1,1,0,*k,0]);source.XPosition=1.2-10*k[0];source.YPosition=.8-10*k[1];source.ZPosition=-10*k[2]
    source.SourcesData.RandomPolarization=False;source.SourcesData.Jx=.6;source.SourcesData.Jy=.8
    source.SourcesData.XPhase=0.;source.SourcesData.YPhase=45.
    detector=n.GetObjectAt(2);detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorRectangle));detector.Material='ABSORB'
    detector.TypeData.UsePixelInterpolation=False
    for pol in [False,True]:
        for flag in range(10):
            for mirror in [0,3]:
                pars(detector,[4,3,8,6,0,0,0,0,0,1,0,-90,90,-90,90,flag,mirror])
                trace=s.Tools.OpenNSCRayTrace()
                try:
                    trace.UsePolarization=pol;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
                    trace.SaveRays=False;trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                    status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
                finally:trace.Close()
                grid=n.GetAllDetectorDataSafe(2,0);ok,power=n.GetDetectorData(2,0,0,0.)
                records.append(dict(polarized=pol,flag=flag,mirroring=mirror,interpolation=detector.TypeData.UsePixelInterpolation,
                    status=status,power=power,pixels=[float(x) for x in grid]))
    (out/'native-detector-components.json').write_text(json.dumps(records,indent=2),encoding='utf8')
    original=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx'
    raw=original.read_bytes();text=raw.decode('utf-16' if raw[:2]==b'\xff\xfe' else 'utf8-sig')
    snapshots=[];interface=assembly.GetType('ZOSAPI.Editors.NCE.INCERow')
    with tempfile.TemporaryDirectory(prefix='nsc-display-contract-') as scratch:
        for slot,flag in [(5,0),(5,1),(4,0),(4,2)]:
            number=0;lines=[]
            for line in text.splitlines():
                c=line.split()
                if c[:1]==['NSOH']:number+=1
                if number==4 and c[:2]==['NSCS','4']:c[slot+1]=str(flag);line='  '+' '.join(c)
                lines.append(line)
            path=Path(scratch)/'control.zmx';path.write_text('\n'.join(lines)+'\n',encoding='utf-16')
            if not s.LoadFile(str(path),False):raise RuntimeError('Native option control failed')
            obj=s.NCE.GetObjectAt(4);groups={}
            for group in interface.GetProperties():
                if not group.PropertyType.IsInterface:continue
                try:
                    instance=group.GetValue(obj);values={}
                    for prop in group.PropertyType.GetProperties():
                        if prop.GetIndexParameters().Length:continue
                        t=prop.PropertyType
                        if t.IsPrimitive or t.IsEnum or t.FullName=='System.String':values[prop.Name]=str(prop.GetValue(instance))
                    groups[group.Name]=values
                except Exception as error:groups[group.Name]=dict(error=str(error).splitlines()[0])
            snapshots.append(dict(slot=slot,flag=flag,properties=groups))
    (out/'native-object-display-options.json').write_text(json.dumps(snapshots,indent=2),encoding='utf8')
    print('Completed 40 detector and four display controls',flush=True)
finally:
    if app is not None:app.CloseApplication()

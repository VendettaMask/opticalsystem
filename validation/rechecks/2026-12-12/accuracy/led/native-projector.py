"""Original projector optics with independent single-ray launches; not a substitute for its full trace."""
import hashlib,json,sys,math
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True);import tempfile;scratch=tempfile.TemporaryDirectory(prefix='polar-projector-');work=Path(scratch.name)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
def read(data,name):
    m=next(m for m in data.GetType().GetMethods() if m.Name==name);ps=m.GetParameters()
    v=getattr(data,name)(*[System.Activator.CreateInstance(p.ParameterType.GetElementType()) for p in ps])
    return bool(v[0]),{p.Name:(str(x) if x is not None and p.ParameterType.GetElementType().IsEnum else x) for p,x in zip(ps,v[1:])}
def pars(obj,values):
    for i,v in enumerate(values,1):
        c=obj.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
        if str(c.DataType)=='Integer':c.IntegerValue=int(v)
        else:c.DoubleValue=float(v)
app=api.ZOSAPI_Connection().CreateNewApplication();records=[]
original=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx'
raw=original.read_bytes();text=raw.decode('utf-16' if raw[:2]==b'\xff\xfe' else 'utf8-sig')
lines=[]
for line in text.splitlines():
    c=line.split()
    if c[:1]==['UNIT']:c[3]='W';line=' '.join(c)
    lines.append(line)
input_file=work/'input-watts.zmx';input_file.write_text('\n'.join(lines)+'\n',encoding='utf-16')
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No independent native API')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    for number,(x,y,l,m) in enumerate([(0,0,0,0),(1,2,0,0),(-1,-2,0,0),(.3,-.8,.04,.03),(-.4,.9,-.04,.02),(1.1,.7,.01,-.03),(-1.1,-.7,-.01,.03)]):
        if not s.LoadFile(str(input_file.resolve()),False):raise RuntimeError('Native original load failed')
        if '--exact' in sys.argv:
            for index in [3,5]:
                obj=s.NCE.GetObjectAt(index);obj.TypeData.FastRayTrace=False;obj.TypeData.UseFastApproximateRayTrace=False
        for arg in sys.argv:
            if arg.startswith('--segments='):
                count=int(arg.split('=')[1])
                for index in [3,5]:
                    obj=s.NCE.GetObjectAt(index);obj.DrawData.NumSegments1=count;obj.DrawData.NumSegments2=count
        source=s.NCE.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
        k=[l,m,math.sqrt(1-l*l-m*m)];pars(source,[1,1,1,1,0,*k,0]);source.XPosition=x;source.YPosition=y;source.ZPosition=0.
        source.SourcesData.RandomPolarization=False;source.SourcesData.Jx=.6;source.SourcesData.Jy=.8;source.SourcesData.XPhase=0;source.SourcesData.YPhase=45
        key='ray-'+str(number);s.SaveAs(str((work/(key+'.zmx')).resolve()))
        trace=s.Tools.OpenNSCRayTrace()
        try:
            trace.UsePolarization=True;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
            trace.SaveRays=True;trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
            trace.SaveRaysFile=key+'.zrd';trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
            status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
        finally:trace.Close()
        detectors=[]
        for index in [4,7]:
            grid=s.NCE.GetAllDetectorDataSafe(index,0);ok,power=s.NCE.GetDetectorData(index,0,0,0.)
            if not ok:raise RuntimeError('Native detector unavailable')
            detectors.append(dict(number=index,total=power,pixelCount=grid.Length,pixels={str(j):float(v) for j,v in enumerate(grid) if float(v)!=0.0}))
        reader=s.Tools.OpenRayDatabaseReader()
        try:
            reader.ZRDFile=str((work/(key+'.zrd')).resolve());reader.RunAndWaitForCompletion();data=reader.GetResults()
            if data is None:raise RuntimeError('Native ray data missing')
            valid,ray=read(data,'ReadNextResult');segments=[]
            if not valid:raise RuntimeError('Native ray launch missing')
            while True:
                valid,segment=read(data,'ReadNextSegmentFull')
                if not valid:break
                segments.append(segment)
        finally:reader.Close()
        records.append(dict(control=number,position=[x,y,0],direction=k,status=status,detectors=detectors,segments=segments,
            originalSha256=hashlib.sha256(original.read_bytes()).hexdigest(),powerUnit='W',polarized=True,sourceJones=[.6,.8,0,45],fastRayTraceDisabled='--exact' in sys.argv))
        (out/'native-projector-rays.json').write_text(json.dumps(records,indent=2),encoding='utf8');print('DONE '+key,flush=True)
finally:
    if app is not None:app.CloseApplication()
    scratch.cleanup()

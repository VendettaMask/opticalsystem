import json,sys
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
def read(data,name):
    m=next(m for m in data.GetType().GetMethods() if m.Name==name);ps=m.GetParameters()
    args=[System.Activator.CreateInstance(p.ParameterType.GetElementType()) for p in ps]
    v=getattr(data,name)(*args)
    return bool(v[0]),{p.Name:(str(x) if x is not None and p.ParameterType.GetElementType().IsEnum else x) for p,x in zip(ps,v[1:])}
original=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Coherence Interference and Diffraction/Interference Example 2- A Mach-Zehnder Interferometer.ZMX'
lines=[];number=0
for l in original.read_text(encoding='utf-16').splitlines():
    c=l.split()
    if c[:1]==['NSOH']:
        if number==1:lines.extend(['  NSOD 7 0','  NSOD 8 1','  NSOD 9 0'])
        number+=1
        if number==1:c[1]='NSC_SRAY';l='  '+' '.join(c)
    if number==1 and c[:1]==['NSOD']:
        n=int(c[1]);c[2]=str({1:1,2:1,3:1,4:1,5:0,6:0}[n]);l='  '+' '.join(c)
    lines.append(l)
file=out/'chief-input.zmx';file.write_text('\n'.join(lines)+'\n',encoding='utf-16')
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No native API server')
    app.ShowChangesInUI=False;s=app.PrimarySystem;s.LoadFile(str(file.resolve()),False)
    trace=s.Tools.OpenNSCRayTrace()
    try:
        trace.SplitNSCRays=True;trace.UsePolarization=True;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
        trace.SaveRays=True;trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
        trace.SaveRaysFile=str((out/'chief.zrd').resolve());trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
        status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,threshold=trace.DeadRayThreshold,message=str(trace.ErrorMessage))
    finally:trace.Close()
    reader=s.Tools.OpenRayDatabaseReader()
    try:
        reader.ZRDFile=str((out/'chief.zrd').resolve());reader.RunAndWaitForCompletion();data=reader.GetResults();rays=[]
        if data is None:raise RuntimeError(str(reader.ErrorMessage))
        while True:
            valid,ray=read(data,'ReadNextResult')
            if not valid:break
            segments=[]
            while True:
                valid,seg=read(data,'ReadNextSegmentFull')
                if not valid:break
                segments.append(seg)
            rays.append(dict(result=ray,segments=segments))
    finally:reader.Close()
    grid=s.NCE.GetAllDetectorDataSafe(9,0);ok,power=s.NCE.GetDetectorData(9,0,0,0.)
    (out/'native-chief.json').write_text(json.dumps(dict(status=status,power=power,rays=rays),indent=2))
    print(json.dumps(dict(status=status,power=power,segments=sum(len(r['segments']) for r in rays))),flush=True)
finally:
    if app is not None:app.CloseApplication()

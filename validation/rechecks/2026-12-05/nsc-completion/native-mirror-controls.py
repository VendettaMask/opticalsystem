"""Independent angle/Jones controls for the documented uncoated MIRROR contract."""
import json,re,sys
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
def read(data,name):
    m=next(m for m in data.GetType().GetMethods() if m.Name==name);ps=m.GetParameters()
    v=getattr(data,name)(*[System.Activator.CreateInstance(p.ParameterType.GetElementType()) for p in ps])
    return bool(v[0]),{p.Name:(str(x) if x is not None and p.ParameterType.GetElementType().IsEnum else x) for p,x in zip(ps,v[1:])}
raw=(repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Coherence Interference and Diffraction/Interference Example 2- A Mach-Zehnder Interferometer.ZMX').read_text(encoding='utf-16')
starts=[m.start() for m in re.finditer(r'(?m)^  NSOH ',raw)]
end=starts[-1]+re.search(r'(?m)^SURF ',raw[starts[-1]:]).start()
prefix=raw[:starts[0]];tail=raw[end:];source=raw[starts[0]:starts[1]];mirror=raw[starts[4]:starts[5]]
app=api.ZOSAPI_Connection().CreateNewApplication();records=[]
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No native API server')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    for angle in [0,30,45,60,80]:
        for pol,jx,jy,phase in [('X',1,0,0),('Y',0,1,0),('circular',1,1,90)]:
            lines=[]
            for l in source.splitlines():
                c=l.split()
                if c[:1]==['NSOH']:c[1]='NSC_SRAY';l='  '+' '.join(c)
                if c[:1]==['NSOD']:
                    c[2]=str({1:1,2:1,3:1,4:1,5:0,6:0}[int(c[1])]);l='  '+' '.join(c)
                if c[:2]==['NSCS','6']:c[2:7]=['0',str(jx),str(jy),'0',str(phase)];l='  '+' '.join(c)
                if c[:1]==['NSOP']:l='  NSOP 0 0 -10 0 0 0'
                lines.append(l)
            lines+=['  NSOD 7 0','  NSOD 8 1','  NSOD 9 0']
            surface=re.sub(r'(?m)^  NSOP .*$',f'  NSOP 0 0 0 {angle} 0 0 MIRROR',mirror)
            key=f'angle{angle}-{pol}';file=out/(key+'.zmx');file.write_text(prefix+'\n'.join(lines)+'\n'+surface+tail,encoding='utf-16')
            if not s.LoadFile(str(file.resolve()),False):raise RuntimeError('Control load failed')
            trace=s.Tools.OpenNSCRayTrace()
            try:
                trace.UsePolarization=True;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
                trace.SaveRays=True;trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
                trace.SaveRaysFile=str((out/(key+'.zrd')).resolve());trace.RunAndWaitForCompletion()
                status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
            finally:trace.Close()
            reader=s.Tools.OpenRayDatabaseReader()
            try:
                reader.ZRDFile=str((out/(key+'.zrd')).resolve());reader.RunAndWaitForCompletion();data=reader.GetResults()
                if data is None:raise RuntimeError('No native paths')
                ok,ray=read(data,'ReadNextResult');segments=[]
                while True:
                    ok,seg=read(data,'ReadNextSegmentFull')
                    if not ok:break
                    segments.append(seg)
            finally:reader.Close()
            records.append(dict(file=file.name,angle=angle,polarization=pol,status=status,segments=segments))
            (out/'native-mirror-rays.json').write_text(json.dumps(records,indent=2));print('DONE '+key,flush=True)
finally:
    if app is not None:app.CloseApplication()

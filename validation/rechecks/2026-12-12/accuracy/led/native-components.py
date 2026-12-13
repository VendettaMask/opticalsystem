"""Check every polarized detector component + all copy modes independently of LED optics."""
from pathlib import Path
import json,sys,math
out=Path(__file__).resolve().parent
repo=out.parents[4]
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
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
    pars(source,[1,1,1,1,0,*k,0])
    source.SourcesData.RandomPolarization=False;source.SourcesData.Jx=.6;source.SourcesData.Jy=.8
    source.SourcesData.XPhase=0.;source.SourcesData.YPhase=45.
    detector=n.GetObjectAt(2);detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorRectangle));detector.Material='ABSORB'
    detector.TypeData.UsePixelInterpolation=False
    wavelength=s.SystemData.Wavelengths.GetWavelength(1).Wavelength*.001
    for step in [-1,0,1,2,3]:
        distance=.5 if step==-1 else 10+step*wavelength/4
        source.XPosition=1.2-distance*k[0];source.YPosition=.8-distance*k[1];source.ZPosition=-distance*k[2]
        for flag in range(10):
            for mirror in (range(7) if step==-1 else [0,3]):
                pars(detector,[4,3,8,6,0,0,0,0,0,1,0,-90,90,-90,90,flag,mirror])
                trace=s.Tools.OpenNSCRayTrace()
                try:
                    trace.UsePolarization=True;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
                    trace.SaveRays=False;trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                    status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
                finally:trace.Close()
                grid=n.GetAllDetectorDataSafe(2,0);ok,power=n.GetDetectorData(2,0,0,0.)
                assert ok and status['succeeded'] and status['errors']==0
                records.append(dict(distance=distance,step=step,wavelength=wavelength,polarized=True,flag=flag,mirroring=mirror,
                    interpolation=detector.TypeData.UsePixelInterpolation,status=status,power=power,pixels=[float(x) for x in grid]))
            (out/'native-components.json').write_text(json.dumps(records,indent=2),encoding='utf8')
            print(step,flag,len(records),flush=True)
finally:
    if app is not None:app.CloseApplication()

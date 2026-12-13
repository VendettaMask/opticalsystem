"""Independent deterministic ray controls, with complete segment positions/directions/path."""
import json, math, sys, hashlib, time
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
app=api.ZOSAPI_Connection().CreateNewApplication()
def pars(obj,values):
    for i,v in enumerate(values,1):
        c=obj.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
        if str(c.DataType)=='Integer':c.IntegerValue=int(v)
        else:c.DoubleValue=float(v)
def read(data,name):
    method=next(m for m in data.GetType().GetMethods() if m.Name==name)
    ps=method.GetParameters();args=[System.Activator.CreateInstance(p.ParameterType.GetElementType()) for p in ps]
    values=getattr(data,name)(*args)
    return bool(values[0]),{p.Name:(str(v) if v is not None and p.ParameterType.GetElementType().IsEnum else v) for p,v in zip(ps,values[1:])}
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No native server')
    app.ShowChangesInUI=False;results=[]
    for number in (1,3):
        path=next((repo/"src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Geometry Creation").glob(f"Ring Array Example {number}-*.ZMX"))
        folder=out/f"ring-{number}"
        folder.mkdir(exist_ok=True)
        system=app.PrimarySystem
        if not system.LoadFile(str(path),False): raise RuntimeError('Native system unavailable')
        full=[]
        for stage in ('original','edited','reopened'):
            if stage=='edited':system.NCE.GetObjectAt(3).GetObjectCell(api.Editors.NCE.ObjectColumn.Par7).DoubleValue=2
            if stage=='reopened' and not system.LoadFile(str(folder/'edited.zmx'),False):raise RuntimeError('Saved edit reopen failed')
            saved=folder/(stage+'.zmx');system.SaveAs(str(saved));trace=system.Tools.OpenNSCRayTrace();start=time.perf_counter()
            try:
                trace.UsePolarization=number==3;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False;trace.SaveRays=False
                trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage),
                    polarized=trace.UsePolarization,split=trace.SplitNSCRays,scatter=trace.ScatterNSCRays,ignoreErrors=trace.IgnoreErrors,progress=trace.Progress)
            finally:trace.Close()
            system.SaveAs(str(saved));source=system.NCE.GetObjectAt(1);detector=system.NCE.GetObjectAt(5)
            nx=detector.GetObjectCell(api.Editors.NCE.ObjectColumn.Par3).IntegerValue;ny=detector.GetObjectCell(api.Editors.NCE.ObjectColumn.Par4).IntegerValue
            flux=[]
            for pixel in range(1,nx*ny+1):
                ok,v=system.NCE.GetDetectorData(5,pixel,0,0.)
                if not ok:raise RuntimeError('Full detector read failed')
                flux.append(v)
            full.append(dict(stage=stage,status=status,seconds=time.perf_counter()-start,inputSha256=hashlib.sha256(saved.read_bytes()).hexdigest(),
                originalSha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                sourceRaysDeclared=source.GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue,
                nativeCompletedLaunchCountVerified=False,sameIncidentRays=False,numericalParityCertified=False,
                width=nx,height=ny,totalPowerWatts=sum(flux),flux=flux))
            (out/f'native-full-{number}.json').write_text(json.dumps(full),encoding='utf8');print(number,stage,status,'power',sum(flux),flush=True)
        if not system.LoadFile(str(path),False):raise RuntimeError('Original load failed')
        source=system.NCE.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
        source.SourcesData.RandomPolarization=False;source.SourcesData.Jx=0;source.SourcesData.Jy=1
        source.SourcesData.XPhase=0;source.SourcesData.YPhase=0
        pars(source,[1,1,1,1,0,0,0,1,0])
        for x,y in [(.1,.2),(.93,.1),(1.03,.1),(1.5,.05),(1.83,1.4),(2.33,.21),(2.73,.84),(.9,1.69),(1.71,.56),(.84,-1.21)]:
            source.XPosition=x;source.YPosition=y
            key=f"ray-{number}-{len(results)}";system.SaveAs(str((out/(key+'.zmx')).resolve()));trace=system.Tools.OpenNSCRayTrace()
            try:
                trace.UsePolarization=number==3;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
                trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
                trace.SaveRays=True;trace.SaveRaysFile=str((out/(key+'.zrd')).resolve());trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage),savedFile=str(trace.SaveRaysFile),format=str(trace.ZRDFormat))
                print(json.dumps(status),flush=True)
            finally:trace.Close()
            reader=system.Tools.OpenRayDatabaseReader()
            try:
                reader.ZRDFile=str((out/(key+'.zrd')).resolve());reader.RunAndWaitForCompletion();data=reader.GetResults()
                if data is None:raise RuntimeError('Native ray database missing: '+str(reader.ErrorMessage))
                rays=[]
                while True:
                    valid,ray=read(data,'ReadNextResult')
                    if not valid:break
                    segments=[]
                    while True:
                        valid,segment=read(data,'ReadNextSegmentFull')
                        if not valid:break
                        segments.append(segment)
                    rays.append(dict(result=ray,segments=segments))
            finally:reader.Close()
            results.append(dict(original=path.name,source=[source.XPosition,source.YPosition,source.ZPosition],status=status,rays=rays))
            (out/'native-paired.json').write_text(json.dumps(results,indent=2),encoding='utf8')
            print('DONE '+key,flush=True)
finally:
    if app is not None:app.CloseApplication()

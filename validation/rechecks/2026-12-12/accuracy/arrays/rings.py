"""Independent deterministic ray controls, with complete segment positions/directions/path."""
import json, math, sys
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
    for radius, x, y, dx in [(r,x,y,dx) for r in (.8,1,1.2) for x,y,dx in [(0.,.0,0.),(.04,.0,0.),(-.04,.0,0.),(.16,.0,0.),(.001,.04,0.),(-.2,.03,.5),(-.3,.05,1),(-.5,.0,1),(.3,.0,-1),(.7,.01,0)]]:
        mode=beta=gamma=epsilon=0
        system=app.PrimarySystem;system.New(False);system.MakeNonSequential();nce=system.NCE
        waves=system.SystemData.Wavelengths
        while waves.NumberOfWavelengths>1:waves.RemoveWavelength(waves.NumberOfWavelengths)
        waves.GetWavelength(1).Wavelength=.55
        while nce.NumberOfObjects<4:nce.InsertNewObjectAt(nce.NumberOfObjects+1)
        source=nce.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
        pars(source,[1,1,1,1,0,dx,0,1,0])
        b=math.radians(beta);g=math.radians(gamma)
        rho=radius if mode==0 else abs(radius)*math.sin(b)
        source.XPosition=x-10*dx;source.YPosition=y
        source.ZPosition=(0 if mode==0 else radius*(1-math.cos(b)))-10
        lens=nce.GetObjectAt(2);lens.ChangeType(lens.GetObjectTypeSettings(api.Editors.NCE.ObjectType.StandardLens))
        lens.Material='N-BK7';pars(lens,[3,0,1,1,1,-3,0,1,1])
        lens.TypeData.RaysIgnoreObject=api.Editors.NCE.RaysIgnoreObjectType.Always
        ring=nce.GetObjectAt(3);ring.ChangeType(ring.GetObjectTypeSettings(api.Editors.NCE.ObjectType.ArrayRing))
        pars(ring,[2,mode,2,radius,17,beta,gamma,360,epsilon])
        detector=nce.GetObjectAt(4);detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorRectangle))
        detector.ZPosition=100;detector.Material='ABSORB';pars(detector,[100,100,11,11])
        key=f'control-{len(results)}';system.SaveAs(str((out/(key+'.zmx')).resolve()));trace=system.Tools.OpenNSCRayTrace()
        try:
            trace.UsePolarization=False;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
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
        print("PATH",radius,x,y,dx,[[(p["hitObj"],p["insideOf"],p["hitFace"],round(p["x"],5),round(p["z"],5),round(p["l"],4),round(p["index"],6)) for p in r["segments"]] for r in rays],flush=True);results.append(dict(x=x,y=y,dx=dx,mode=mode,radius=radius,beta=beta,gamma=gamma,alpha=17,epsilon=epsilon,source=[source.XPosition,source.YPosition,source.ZPosition],status=status,rays=rays))
        (out/'native-ring-rays.json').write_text(json.dumps(results,indent=2),encoding='utf8')
        print('DONE '+key,flush=True)
finally:
    if app is not None:app.CloseApplication()

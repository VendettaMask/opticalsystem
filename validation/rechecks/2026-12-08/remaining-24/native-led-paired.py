"""Actual LED optical assembly, identical single emitted rays, scatter disabled only in this control."""
import json,math,sys
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
app=api.ZOSAPI_Connection().CreateNewApplication();records=[]
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    source=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX'
    if not s.LoadFile(str(source),False):raise RuntimeError('Original LED load failed')
    emitter=s.NCE.GetObjectAt(3);emitter.ChangeType(emitter.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
    emitter.SourcesData.RandomPolarization=False;emitter.SourcesData.Jx=.6;emitter.SourcesData.Jy=.8;emitter.SourcesData.XPhase=0;emitter.SourcesData.YPhase=45
    for angle,phi in ((0,0),(20,35),(60,123),(120,17),(150,72)):
        t=math.radians(angle);p=math.radians(phi);direction=(math.sin(t)*math.cos(p),math.sin(t)*math.sin(p),math.cos(t))
        values=[1,1,1,1,0,*direction,0]
        for i,value in enumerate(values,1):
            c=emitter.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
            if str(c.DataType)=='Integer':c.IntegerValue=int(value)
            else:c.DoubleValue=float(value)
        tag='control-'+str(len(records));file=out/(tag+'.zmx');s.SaveAs(str(file));trace=s.Tools.OpenNSCRayTrace()
        try:
            trace.SplitNSCRays=False;trace.UsePolarization=True;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
            trace.SaveRays=True;trace.SaveRaysFile=tag+'.zrd';trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
            trace.ClearDetectors(0);trace.RunAndWaitForCompletion();status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
        finally:trace.Close()
        s.SaveAs(str(file));reader=s.Tools.OpenRayDatabaseReader()
        try:
            reader.ZRDFile=str(out/(tag+'.zrd'));reader.RunAndWaitForCompletion();result=reader.GetResults();rays=[]
            def read(name):
                m=next(m for m in result.GetType().GetMethods() if m.Name==name);p=m.GetParameters()
                values=getattr(result,name)(*[System.Activator.CreateInstance(v.ParameterType.GetElementType()) for v in p])
                return bool(values[0]),{v.Name:(str(x) if x is not None and v.ParameterType.GetElementType().IsEnum else x) for v,x in zip(p,values[1:])}
            while True:
                valid,r=read('ReadNextResult')
                if not valid:break
                segments=[]
                while True:
                    valid,seg=read('ReadNextSegmentFull')
                    if not valid:break
                    segments.append(seg)
                rays.append(dict(ray=r,segments=segments))
        finally:reader.Close()
        records.append(dict(file=file.name,angle=angle,phi=phi,status=status,rays=rays,scattering=False,fullOriginalSourceReference=False))
        (out/'native-led-paired.json').write_text(json.dumps(records,indent=2),encoding='utf8');print('DONE',tag,status,flush=True)
finally:
    if app is not None:app.CloseApplication()

"""Independent detector geometry and angular deposition controls; no user UI."""
import json, math, sys
from pathlib import Path
repo=Path(sys.argv[1]); out=Path(sys.argv[2]); out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY); app=api.ZOSAPI_Connection().CreateNewApplication()
import System
records=[]
def pars(obj,values):
    for i,v in enumerate(values,1):
        c=obj.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
        if str(c.DataType)=='Integer': c.IntegerValue=int(v)
        else: c.DoubleValue=float(v)
try:
    if app is None or not app.IsValidLicenseForAPI: raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False; s=app.PrimarySystem; s.New(False); s.MakeNonSequential(); n=s.NCE
    while n.NumberOfObjects<2: n.InsertNewObjectAt(n.NumberOfObjects+1)
    source=n.GetObjectAt(1); source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
    detector=n.GetObjectAt(2); detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorPolar))
    maximum,radius,radial,azimuth=(float(v) for v in sys.argv[3].split(',')) if len(sys.argv)>3 else (180,10,19,36)
    detector.Material='ABSORB'; pars(detector,[maximum,radius,radial,azimuth,0])
    methods=[str(m) for m in n.GetType().GetMethods() if 'Polar' in str(m.Name)]
    (out/'methods.json').write_text(json.dumps(methods,indent=2),encoding='utf8')
    print(methods,flush=True)
    s.SystemData.Wavelengths.GetWavelength(1).Wavelength=.55
    for interp in (False,True):
        detector.TypeData.UsePixelInterpolation=interp
        for theta,phi,origin in ((0,0,(0,0,0)),(12,17,(0,0,0)),(40,62,(1,-.7,2)),(.53*maximum,358,(0,0,0)),(maximum-5,5,(0,0,0))):
            t=math.radians(theta); p=math.radians(phi); d=(math.sin(t)*math.cos(p),math.sin(t)*math.sin(p),math.cos(t))
            source.XPosition,source.YPosition,source.ZPosition=origin; pars(source,[1,1,1,1,0,*d,0])
            tag='ray-'+str(len(records)); s.SaveAs(str(out/(tag+'.zmx')))
            trace=s.Tools.OpenNSCRayTrace()
            try:
                trace.SplitNSCRays=False; trace.UsePolarization=False; trace.ScatterNSCRays=False; trace.IgnoreErrors=False
                trace.SaveRays=True; trace.SaveRaysFile=tag+'.ZRD'; trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
                trace.ClearDetectors(0); trace.RunAndWaitForCompletion()
                status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors)
            finally: trace.Close()
            values=[]
            for pixel in range(1,int(radial*azimuth)+1):
                ok,value=n.GetPolarDetectorData(2,pixel,System.Enum.ToObject(api.Editors.NCE.PolarDetectorDataType,1),0.)
                if not ok: raise RuntimeError('Polar detector data unavailable')
                if value: values.append(dict(pixel=pixel,power=value))
            reader=s.Tools.OpenRayDatabaseReader()
            try:
                reader.ZRDFile=str(out/(tag+'.ZRD')); reader.RunAndWaitForCompletion(); result=reader.GetResults(); rays=[]
                def read(name):
                    method=next(m for m in result.GetType().GetMethods() if m.Name==name); parameters=method.GetParameters()
                    values=getattr(result,name)(*[System.Activator.CreateInstance(p.ParameterType.GetElementType()) for p in parameters])
                    return bool(values[0]),{p.Name:(str(v) if v is not None and p.ParameterType.GetElementType().IsEnum else v) for p,v in zip(parameters,values[1:])}
                while True:
                    valid,ray=read('ReadNextResult')
                    if not valid: break
                    parts=[]
                    while True:
                        valid,seg=read('ReadNextSegmentFull')
                        if not valid: break
                        parts.append(seg)
                    rays.append(dict(header=ray,segments=parts))
            finally: reader.Close()
            records.append(dict(maximum=maximum,radius=radius,radial=int(radial),azimuth=int(azimuth),theta=theta,phi=phi,origin=origin,direction=d,interpolation=interp,status=status,pixels=values,rays=rays))
            (out/'native-polar.json').write_text(json.dumps(records,indent=2),encoding='utf8'); print('DONE',tag,flush=True)
finally:
    if app is not None: app.CloseApplication()

"""Independent detector controls. Six ordered children, two per target, one full incident ZRD per control."""
from pathlib import Path
import sys,json,hashlib,tempfile,math
out=Path(__file__).resolve().parent
root=out.parents[4]
importance=True
source=root/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Scattering'/('Tabular BSDF scattering surface'+(' with Importance Sampling' if importance else '')+'.ZMX')
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No ZOS-API license')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    if not s.LoadFile(str(source),False):raise RuntimeError('Load failed')
    catalog=Path(app.ZemaxDataDir)/'ScatterData/BrownVinyl.bsdf'
    report=dict(sha256=hashlib.sha256(source.read_bytes()).hexdigest(),catalogSha256=hashlib.sha256(catalog.read_bytes()).hexdigest(),
                version=str(app.ZOSMajorVersion)+'.'+str(app.ZOSMinorVersion),records=[])
    n=s.NCE
    count=n.GetObjectAt(1).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2)
    assert count.IntegerValue==1000000
    with tempfile.TemporaryDirectory() as temp:
        s.SaveAs(str(Path(temp)/'control.zmx'))
        cases=[
            [(12.5,0,49),(17.5,45,45),(25,95,45)],
            [(24.3,4.2,47),(25.7,65.8,46),(34.3,134.2,41)],
            [(25.7,5.8,47),(24.3,64.2,46),(35.7,135.8,41)],
            [(45,15,51),(55,35,48),(65,75,41)],
            [(79.3,0,35),(80.7,45,31),(85,75,19)],
            [(80.8,0,35),(82,45,31),(87,75,16)],
            [(84,5,32),(88,35,21),(89.7,60,17)],
            [(2.5,160,46),(7.5,70,45),(44.8,45,39)],
            [(40,-40,22),(40,40,36),(40,140,39)],
            [(40,-40,36),(40,40,22),(40,140,28)],
        ]
        rays=1
        count.IntegerValue=1
        for j,case in enumerate(cases):
            positions=[]
            for i,(theta,phi,d) in enumerate(case,3):
                a=math.radians(theta);p=math.radians(phi)
                xyz=(d*math.sin(a)*math.sin(p),-10+d*(math.cos(a)*math.sqrt(.75)+math.sin(a)*math.cos(p)*.5),2+10/math.sqrt(3)+d*(math.cos(a)*.5-math.sin(a)*math.cos(p)*math.sqrt(.75)))
                obj=n.GetObjectAt(i)
                obj.XPosition,obj.YPosition,obj.ZPosition=xyz
                positions.append(xyz)
            trace=s.Tools.OpenNSCRayTrace()
            try:
                trace.SplitNSCRays=True;trace.ScatterNSCRays=True;trace.UsePolarization=True;trace.IgnoreErrors=False
                trace.SaveRays=rays==1
                if rays==1:
                    trace.SaveRaysFile='control.zrd'
                    trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
                trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                record=dict(positions=positions,case=case,rays=rays,succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage),detectors=[])
                assert record['succeeded'] and record['errors']==0
            finally:trace.Close()
            if rays==1:
                reader=s.Tools.OpenRayDatabaseReader()
                try:
                    reader.ZRDFile=str(Path(temp)/'control.zrd');reader.RunAndWaitForCompletion();result=reader.GetResults()
                    def read(name):
                        m=next(m for m in result.GetType().GetMethods() if m.Name==name);p=m.GetParameters()
                        values=getattr(result,name)(*[System.Activator.CreateInstance(v.ParameterType.GetElementType()) for v in p])
                        return bool(values[0]),{v.Name:(str(x) if x is not None and v.ParameterType.GetElementType().IsEnum else x) for v,x in zip(p,values[1:])}
                    valid,ray=read('ReadNextResult');assert valid;segments=[]
                    while True:
                        valid,seg=read('ReadNextSegmentFull')
                        if not valid:break
                        segments.append(seg)
                    valid,_=read('ReadNextResult');assert not valid
                    record.update(ray=ray,segments=segments)
                finally:reader.Close()
            print(j,len(segments),[g['hitObj'] for g in segments],flush=True)
            report['records'].append(record)
            (out/'specular.json').write_text(json.dumps(report),encoding='utf-8')
finally:
    if app is not None:app.CloseApplication()

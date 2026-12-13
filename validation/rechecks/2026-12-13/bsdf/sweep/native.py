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
            [(10,0,52),(20,75,54),(45,180,48)],
            [(12.5,0,51),(17.5,45,53),(25,95,48)],
            [(24.4,4.35,52),(25.6,5.65,50),(35.5,174.35,48)],
            [(35,15,53),(44.5,35,50),(54.5,165,47)],
            [(34.3,14.2,52),(45.7,35.8,48),(55.7,164.2,46)],
            [(79.3,0,24),(80.7,180,23),(84,30,16)],
            [(86.5,0,14),(82,180,19),(79.7,120,13)],
            [(2.5,160,47),(7.5,70,48),(64.8,45,33)],
            [(52,90,48),(60,100,42),(70,170,36)],
            [(38,-20,21),(38,20,36),(38,160,42)],
        ]
        rays=1
        count.IntegerValue=1
        for j,case in enumerate(cases):
            positions=[]
            for i,(theta,phi,d) in enumerate(case,3):
                a=math.radians(theta);p=math.radians(phi)
                xyz=(d*math.sin(a)*math.sin(p),-10+d*math.cos(a),2+10/math.sqrt(3)+d*math.sin(a)*math.cos(p))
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
            (out/'sweep.json').write_text(json.dumps(report),encoding='utf-8')
finally:
    if app is not None:app.CloseApplication()

"""Fresh, invisible ZOS-API standalone, original full count and separate single-ray path audit."""
from pathlib import Path
import sys,json,hashlib,tempfile,math
out=Path(__file__).resolve().parent
angles='--angles' in sys.argv
grids='--grids' in sys.argv
root=out.parents[3]
source=root/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Scattering/ABg scattering surface.ZMX'
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No ZOS-API license')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    if not s.LoadFile(str(source),False):raise RuntimeError('Load failed')
    catalog=Path(app.ZemaxDataDir)/'ABg_Data/ABG_DATA.DAT'
    report=dict(sha256=hashlib.sha256(source.read_bytes()).hexdigest(),catalogSha256=hashlib.sha256(catalog.read_bytes()).hexdigest(),
                version=str(app.ZOSMajorVersion)+'.'+str(app.ZOSMinorVersion),records=[])
    n=s.NCE
    count=n.GetObjectAt(1).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2)
    assert count.IntegerValue==1000000
    with tempfile.TemporaryDirectory() as temp:
        s.SaveAs(str(Path(temp)/'control.zmx'))
        if angles or grids:
            emitter=n.GetObjectAt(1)
            emitter.SourcesData.RandomPolarization=False
            emitter.SourcesData.Jx=1
            emitter.SourcesData.Jy=0
            report['control']='X polarized axial ray, mirror tilt sweep, full ZRD.' if angles else 'X-polarized, full count tilted mirror keeping reflected direction fixed.'
        cases=(0,1,5,15,22.5,30,35,40,42,44,44.5,44.99,45,45.01,45.5,46,50,57.5,60,68,70,71,75,80,85,89)
        for item in (cases if angles else (22.5,45,57.5,70,80) if grids else (1000000,1)):
            rays=1 if angles else 1000000 if grids else item
            if angles:n.GetObjectAt(2).TiltAboutX=45+item
            if grids:
                angle=135-2*item
                emitter.TiltAboutX=angle
                emitter.YPosition=-10+math.sqrt(200)*math.sin(math.radians(angle))
                emitter.ZPosition=10-math.sqrt(200)*math.cos(math.radians(angle))
                n.GetObjectAt(2).TiltAboutX=135-item
            if rays==1:count.IntegerValue=1
            trace=s.Tools.OpenNSCRayTrace()
            try:
                trace.SplitNSCRays=True;trace.ScatterNSCRays=True;trace.UsePolarization=True;trace.IgnoreErrors=False
                trace.SaveRays=rays==1
                if rays==1:
                    trace.SaveRaysFile='control.zrd'
                    trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
                trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                record=dict(rays=rays,succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage),detectors=[])
                assert record['succeeded'] and record['errors']==0
            finally:trace.Close()
            if angles or grids:record['angle']=item
            for idx in (() if angles else (3,4)):
                ok,power=n.GetDetectorData(idx,0,0,0.)
                assert ok
                grid=n.GetAllDetectorDataSafe(idx,0)
                record['detectors'].append(dict(index=idx,power=power,grid=[[grid[y,x] for x in range(grid.GetLength(1))] for y in range(grid.GetLength(0))]))
                print('detector',idx,rays,power,flush=True)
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
                    if angles:
                        assert len(segments)==8 and segments[1]['hitObj']==2
                        record['tis']=sum(g['intensity'] for g in segments[3:])/sum(g['intensity'] for g in segments[2:])
                        print(item,record['tis'],flush=True)
                finally:reader.Close()
            report['records'].append(record)
            (out/('native-angles.json' if angles else 'native-grids.json' if grids else 'native.json')).write_text(json.dumps(report),encoding='utf-8')
finally:
    if app is not None:app.CloseApplication()

"""Run with Ansys CPython, in an owned ZOS-API instance. No edits to original samples."""
import json, math, shutil, sys, tempfile, time
from pathlib import Path
out=Path(__file__).resolve().parent
repo=out.parents[3]
sys.dont_write_bytecode=True
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi, DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
steps=16
report=dict(steps=steps,detector=[],led=[])
def checkpoint():
    (out/'native-closure.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
def params(item,values):
    for i,v in enumerate(values,1):
        c=item.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
        if str(c.DataType)=='Integer': c.IntegerValue=int(v)
        else: c.DoubleValue=float(v)
def move(item,origin):
    item.XPosition,item.YPosition,item.ZPosition=origin
def capture(s,scratch,polar):
    trace=s.Tools.OpenNSCRayTrace()
    zrd=scratch/'closure.zrd'
    try:
        trace.SplitNSCRays=False; trace.UsePolarization=True; trace.ScatterNSCRays=False; trace.IgnoreErrors=False
        trace.SaveRays=True; trace.SaveRaysFile=zrd.name
        trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
        trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
        status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
        assert status['succeeded'] and status['errors']==0, status
    finally: trace.Close()
    if polar:
        ok,power=s.NCE.GetPolarDetectorData(4,0,System.Enum.ToObject(api.Editors.NCE.PolarDetectorDataType,1),0.)
    else:
        ok,power=s.NCE.GetDetectorData(2,0,0,0.)
    assert ok and power>0
    reader=s.Tools.OpenRayDatabaseReader()
    try:
        reader.ZRDFile=str(zrd);reader.RunAndWaitForCompletion();result=reader.GetResults()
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
    finally:reader.Close()
    return dict(status=status,ray=ray,segments=segments,power=power)
def run(s,scratch):
    s.New(False);s.MakeNonSequential();n=s.NCE
    while n.NumberOfObjects<2:n.InsertNewObjectAt(n.NumberOfObjects+1)
    source=n.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
    k=[.12,.06,1.];length=math.sqrt(sum(v*v for v in k));k=[v/length for v in k]
    params(source,[1,1,1,1,0,*k,0])
    source.SourcesData.RandomPolarization=False;source.SourcesData.Jx=.6;source.SourcesData.Jy=.8
    source.SourcesData.XPhase=0.;source.SourcesData.YPhase=45.
    detector=n.GetObjectAt(2);detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorRectangle))
    detector.Material='ABSORB'; detector.TypeData.UsePixelInterpolation=False
    period=s.SystemData.Wavelengths.GetWavelength(1).Wavelength*.001
    s.SaveAs(str(scratch/'components.zmx'))
    print('Detector wavelength mm',period,flush=True)
    for step in range(steps):
        distance=10-period*step/steps
        move(source,[1.2-distance*k[0],.8-distance*k[1],-distance*k[2]])
        for flag in range(5):
            params(detector,[4,3,8,6,0,0,0,0,0,1,0,-90,90,-90,90,flag,0])
            row=capture(s,scratch,False)
            assert [seg['hitObj'] for seg in row['segments']]==[1,2]
            report['detector'].append(dict(step=step,flag=flag,distance=distance,**row))
        checkpoint()
        print('Detector step',step,'done',flush=True)
    initial=json.loads((out/'native-sweep.json').read_bytes())['captures']
    for old in initial:
        if old['step']!=0 or old['angle'] not in (60,120,150):continue
        orig=out.parents[1]/'2026-12-08/remaining-24/native-led-paired'/old['file']
        local=scratch/orig.name
        shutil.copy2(orig,local)
        if not s.LoadFile(str(local),False): raise RuntimeError('Cannot open LED control copy')
        emitter=s.NCE.GetObjectAt(3)
        origin=old['emitter'];k=[old['segments'][0][a] for a in 'lmn']
        period=old['ray']['wlUM']*.001/old['segments'][1]['index']
        for step in range(steps):
            shift=period*step/steps
            move(emitter,[a+shift*b for a,b in zip(origin,k)])
            row=capture(s,scratch,True)
            assert [a['hitObj'] for a in row['segments']]==[a['hitObj'] for a in old['segments']]
            report['led'].append(dict(step=step,angle=old['angle'],shift=shift,**row))
        checkpoint()
        print('LED angle',old['angle'],'done',flush=True)
def ids():return [p.Id for p in System.Diagnostics.Process.GetProcessesByName('OpticStudio')]
with tempfile.TemporaryDirectory(prefix='closure-',dir=out) as scratch:
    print('Before',ids(),flush=True)
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No independent license')
        print('After create',ids(),flush=True)
        app.ShowChangesInUI=False
        run(app.PrimarySystem,Path(scratch))
    finally:
        if app is not None:app.CloseApplication()
        time.sleep(1)
        print('After CloseApplication',ids(),flush=True)
print('Captured',len(report['detector']),len(report['led']),flush=True)

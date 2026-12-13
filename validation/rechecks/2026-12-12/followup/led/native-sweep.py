"""Independent lossless propagation phase controls. No product assemblies or detector rescaling."""
import hashlib, json, math, sys
from pathlib import Path
repo=Path(__file__).resolve().parents[5]
out=Path(__file__).resolve().parent
source=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX'
previous=repo/'validation/rechecks/2026-12-08/remaining-24/native-led-paired/native-led-paired.json'
controls=json.loads(previous.read_text())
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
app=api.ZOSAPI_Connection().CreateNewApplication()
samples=32
report=dict(sourceSha256=hashlib.sha256(source.read_bytes()).hexdigest(),referenceSha256=hashlib.sha256(previous.read_bytes()).hexdigest(),
            samples=samples,description='Independent single ray path-length sweep in lossless PMMA. First and, after reflection, second flights shortened by equal sub-wavelength lengths. Original 11 objects, unchanged polarization. Not the original random million-ray scene.',captures=[])
def move(item,origin,offset):
    item.XPosition,item.YPosition,item.ZPosition=[v+d for v,d in zip(origin,offset)]
def position(item):
    return [item.XPosition,item.YPosition,item.ZPosition]
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    if not s.LoadFile(str(source),False):raise RuntimeError('Original LED load failed')
    s.SaveAs(str(out/'phase-control.zmx'))
    emitter=s.NCE.GetObjectAt(3);emitter.ChangeType(emitter.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
    emitter.SourcesData.RandomPolarization=False;emitter.SourcesData.Jx=.6;emitter.SourcesData.Jy=.8;emitter.SourcesData.XPhase=0;emitter.SourcesData.YPhase=45
    mirror=s.NCE.GetObjectAt(2)
    e0=position(emitter);m0=position(mirror)
    for control in controls:
        angle=control['angle'];phi=control['phi'];old=control['rays'][0]['segments']
        t=math.radians(angle);p=math.radians(phi);direction=(math.sin(t)*math.cos(p),math.sin(t)*math.sin(p),math.cos(t))
        values=[1,1,1,1,0,*direction,0]
        for i,value in enumerate(values,1):
            c=emitter.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
            if str(c.DataType)=='Integer':c.IntegerValue=int(value)
            else:c.DoubleValue=float(value)
        reflected=old[1]['hitObj']==2
        advance=[old[2][a] if reflected else 0. for a in 'lmn']
        period=control['rays'][0]['ray']['wlUM']*.001/old[1]['index']
        for step in range(samples):
            shift=period*step/samples
            move(mirror,m0,[v*shift for v in advance])
            move(emitter,e0,[(v+k)*shift for v,k in zip(advance,direction)])
            trace=s.Tools.OpenNSCRayTrace()
            try:
                trace.SplitNSCRays=False;trace.UsePolarization=True;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
                trace.SaveRays=True;trace.SaveRaysFile='phase-control.zrd';trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
                trace.ClearDetectors(0);trace.RunAndWaitForCompletion();status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
                assert status['succeeded'] and status['errors']==0
            finally:trace.Close()
            ok,power=s.NCE.GetPolarDetectorData(4,0,System.Enum.ToObject(api.Editors.NCE.PolarDetectorDataType,1),0.)
            if not ok:raise RuntimeError('Live polar power unavailable')
            reader=s.Tools.OpenRayDatabaseReader()
            try:
                reader.ZRDFile=str(out/'phase-control.zrd');reader.RunAndWaitForCompletion();result=reader.GetResults()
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
            assert [seg['hitObj'] for seg in segments]==[seg['hitObj'] for seg in old]
            report['captures'].append(dict(file=control['file'],step=step,angle=angle,phi=phi,shift=shift,emitter=position(emitter),mirror=position(mirror),
                                           livePower=power,status=status,ray=ray,segments=segments))
            if (step+1)%8==0:
                (out/'native-sweep.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
                print('DONE',control['file'],step+1,flush=True)
finally:
    if app is not None:app.CloseApplication()


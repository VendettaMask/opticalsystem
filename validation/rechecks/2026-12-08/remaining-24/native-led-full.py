"""Full original LED, detector edit and native save/reopen, preserving source counts."""
import hashlib,json,sys,time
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
    for stage in ('original','edited','reopened'):
        if stage=='edited':s.NCE.GetObjectAt(4).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).DoubleValue=11.
        if stage=='reopened':
            if not s.LoadFile(str(out/'edited.zmx'),False):raise RuntimeError('Saved native edit reopen failed')
        saved=out/(stage+'.zmx');s.SaveAs(str(saved));trace=s.Tools.OpenNSCRayTrace();start=time.perf_counter()
        try:
            trace.SplitNSCRays=True;trace.UsePolarization=True;trace.ScatterNSCRays=True
            trace.IgnoreErrors='--saved-ignore-errors' in sys.argv;trace.SaveRays=False
            if stage=='original':(out/'trace-api-methods.json').write_text(json.dumps([str(m) for m in trace.GetType().GetMethods()],indent=2),encoding='utf8')
            trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
            status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage),sourceEnergy=trace.GetTotalRayEnergy(),
                polarized=trace.UsePolarization,split=trace.SplitNSCRays,scatter=trace.ScatterNSCRays,ignoreErrors=trace.IgnoreErrors)
            for name in ('Progress','IsRunning'):
                try:status[name]=getattr(trace,name)
                except AttributeError:pass
        finally:trace.Close()
        s.SaveAs(str(saved));detector=s.NCE.GetObjectAt(4);nr=detector.GetObjectCell(api.Editors.NCE.ObjectColumn.Par3).IntegerValue;np=detector.GetObjectCell(api.Editors.NCE.ObjectColumn.Par4).IntegerValue
        flux=[];intensity=[]
        for pixel in range(1,nr*np+1):
            ok,v=s.NCE.GetPolarDetectorData(4,pixel,System.Enum.ToObject(api.Editors.NCE.PolarDetectorDataType,1),0.)
            if not ok:raise RuntimeError('Full native polar flux read failed')
            flux.append(v)
            ok,v=s.NCE.GetPolarDetectorData(4,pixel,System.Enum.ToObject(api.Editors.NCE.PolarDetectorDataType,2),0.)
            if not ok:raise RuntimeError('Full native polar intensity read failed')
            intensity.append(v)
        ok,hits=s.NCE.GetPolarDetectorData(4,-3,System.Enum.ToObject(api.Editors.NCE.PolarDetectorDataType,1),0.)
        records.append(dict(stage=stage,inputSha256=hashlib.sha256(saved.read_bytes()).hexdigest(),sourceRaysDeclared=1_000_000,
            sourceLaunchCountIndependentlyVerified=False,seconds=time.perf_counter()-start,status=status,pixelsRadial=nr,pixelsAzimuth=np,
            hits=hits if ok else None,totalPower=sum(flux),flux=flux,intensity=intensity,numericalParityCertified=False))
        (out/'native-led-full.json').write_text(json.dumps(records,indent=2),encoding='utf8');print('DONE',stage,status,'power',sum(flux),flush=True)
finally:
    if app is not None:app.CloseApplication()

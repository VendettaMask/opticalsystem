"""Original one-million-ray spiral, physical edit and saved reopen. Full detector retained."""
import json,sys,time,hashlib
from pathlib import Path
repo,out=map(Path,sys.argv[1:3]);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
app=api.ZOSAPI_Connection().CreateNewApplication();records=[]
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    original=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Geometry Creation/Ring Array Example 2- Spiral of Archimedes.ZMX'
    if not s.LoadFile(str(original),False):raise RuntimeError('Original load failed')
    for stage in ('original','edited','reopened'):
        if stage=='edited':s.NCE.GetObjectAt(3).GetObjectCell(api.Editors.NCE.ObjectColumn.Par4).DoubleValue=2.1
        if stage=='reopened' and not s.LoadFile(str(out/'edited.zmx'),False):raise RuntimeError('Saved edit reopen failed')
        saved=out/(stage+'.zmx');s.SaveAs(str(saved));trace=s.Tools.OpenNSCRayTrace();start=time.perf_counter()
        try:
            trace.UsePolarization=True;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False;trace.SaveRays=False
            trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
            status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage),
                polarized=trace.UsePolarization,split=trace.SplitNSCRays,scatter=trace.ScatterNSCRays,ignoreErrors=trace.IgnoreErrors,progress=trace.Progress)
        finally:trace.Close()
        s.SaveAs(str(saved));source=s.NCE.GetObjectAt(1);detector=s.NCE.GetObjectAt(4)
        nx=detector.GetObjectCell(api.Editors.NCE.ObjectColumn.Par3).IntegerValue;ny=detector.GetObjectCell(api.Editors.NCE.ObjectColumn.Par4).IntegerValue
        flux=[]
        for pixel in range(1,nx*ny+1):
            ok,v=s.NCE.GetDetectorData(4,pixel,0,0.)
            if not ok:raise RuntimeError('Full detector read failed')
            flux.append(v)
        records.append(dict(stage=stage,status=status,seconds=time.perf_counter()-start,inputSha256=hashlib.sha256(saved.read_bytes()).hexdigest(),
            sourceRaysDeclared=source.GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue,
            nativeCompletedLaunchCountVerified=False,sameIncidentRays=False,numericalParityCertified=False,
            width=nx,height=ny,totalPowerWatts=sum(flux),flux=flux))
        (out/'native-spiral-full.json').write_text(json.dumps(records,indent=2),encoding='utf8');print(stage,status,'power',sum(flux),flush=True)
finally:
    if app is not None:app.CloseApplication()

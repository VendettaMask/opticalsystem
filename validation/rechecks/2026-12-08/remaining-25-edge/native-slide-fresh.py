"""Fresh independent servers eliminate carry-over between original/edit/reopen references."""
import hashlib,json,sys,time
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
inputs=out.parent/'native-slide-full-audited'
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY);records=[]
for stage in ('original','edited','reopened'):
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('Independent license unavailable')
        app.ShowChangesInUI=False;s=app.PrimarySystem;source=inputs/(stage+'.zmx')
        if not s.LoadFile(str(source),False):raise RuntimeError('Independent saved input load failed')
        trace=s.Tools.OpenNSCRayTrace();start=time.perf_counter()
        try:
            trace.UsePolarization=False;trace.SplitNSCRays=False;trace.ScatterNSCRays=True;trace.IgnoreErrors=False;trace.SaveRays=False
            trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
            status=dict(succeeded=trace.Succeeded,sourceEnergy=trace.GetTotalRayEnergy(),errors=trace.DeadRayErrors,
                split=trace.SplitNSCRays,polarized=trace.UsePolarization,scatter=trace.ScatterNSCRays)
        finally:trace.Close()
        grid=s.NCE.GetAllColorDetectorDataSafe(4,False,1);ok,hits=s.NCE.GetColorDetectorData(4,-3,False,1,0,0.,0.)
        if not ok:raise RuntimeError('Independent full detector read failed')
        records.append(dict(stage=stage,inputSha256=hashlib.sha256(source.read_bytes()).hexdigest(),sourceRays=10_000_000,
            actualSettings=status,seconds=time.perf_counter()-start,hits=hits,flux=[float(v) for v in grid],equivalentLaunches=False,
            replacesEarlierCapture=False,numericalParityCertified=False))
        (out/'native-slide-fresh.json').write_text(json.dumps(records,indent=2),encoding='utf8');print(stage,sum(records[-1]['flux']),hits,flush=True)
    finally:
        if app is not None:app.CloseApplication()

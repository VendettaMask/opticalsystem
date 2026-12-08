"""Check live detector results independently of the full-data ray database export."""
import json,sys
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
source=out.parent/'native-led-paired';rows=json.loads((source/'native-led-paired.json').read_text())
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
app=api.ZOSAPI_Connection().CreateNewApplication();records=[]
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    for row in rows:
        if not s.LoadFile(str(source/row['file']),False):raise RuntimeError('Paired LED input load failed')
        trace=s.Tools.OpenNSCRayTrace()
        try:
            trace.UsePolarization=True;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False;trace.SaveRays=False
            trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
            status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,polarized=trace.UsePolarization,split=trace.SplitNSCRays,scatter=trace.ScatterNSCRays)
        finally:trace.Close()
        ok,power=s.NCE.GetPolarDetectorData(4,0,System.Enum.ToObject(api.Editors.NCE.PolarDetectorDataType,1),0.)
        if not ok:raise RuntimeError('Live polar power unavailable')
        records.append(dict(file=row['file'],status=status,power=power,zrdPower=row['rays'][0]['segments'][-1]['intensity']))
        (out/'native-led-live-power.json').write_text(json.dumps(records,indent=2),encoding='utf8');print(records[-1],flush=True)
finally:
    if app is not None:app.CloseApplication()

"""Independent saved-file positions for effective ray-trace physics flags."""
import json,sys
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY);app=api.ZOSAPI_Connection().CreateNewApplication();records=[]
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    for pol,split in ((False,False),(True,False),(True,True)):
        s.New(False);s.MakeNonSequential();source=s.NCE.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
        source.GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue=1
        trace=s.Tools.OpenNSCRayTrace()
        try:
            trace.UsePolarization=pol;trace.SplitNSCRays=split;trace.ScatterNSCRays=False;trace.IgnoreErrors=False;trace.SaveRays=False
            trace.ClearDetectors(0);trace.RunAndWaitForCompletion();actual=dict(polarized=trace.UsePolarization,split=trace.SplitNSCRays,scatter=trace.ScatterNSCRays)
        finally:trace.Close()
        file=out/('flags-'+str(len(records))+'.zmx');s.SaveAs(str(file));raw=file.read_bytes();text=raw.decode('utf-16' if raw.startswith((b'\xff\xfe',b'\xfe\xff')) else 'utf8')
        ns=next(l.strip().split()[1:] for l in text.splitlines() if l.startswith('NSCD '))
        records.append(dict(file=file.name,requested=dict(polarized=pol,split=split),actual=actual,NSCD=ns))
        (out/'native-nsc-flags.json').write_text(json.dumps(records,indent=2),encoding='utf8');print(records[-1],flush=True)
finally:
    if app is not None:app.CloseApplication()

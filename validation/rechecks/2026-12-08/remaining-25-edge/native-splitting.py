"""Independent plane-parallel glass plate: all split/polarization combinations."""
import json,sys
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY);app=api.ZOSAPI_Connection().CreateNewApplication();records=[]
def pars(obj,values):
    for i,v in enumerate(values,1):
        c=obj.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
        if str(c.DataType)=='Integer':c.IntegerValue=int(v)
        else:c.DoubleValue=float(v)
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False;s=app.PrimarySystem;s.New(False);s.MakeNonSequential();n=s.NCE
    while n.NumberOfObjects<3:n.InsertNewObjectAt(n.NumberOfObjects+1)
    source=n.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay));pars(source,[1,1,1,1,0,0,0,1,0])
    s.SystemData.Wavelengths.GetWavelength(1).Wavelength=.55
    lens=n.GetObjectAt(2);lens.ChangeType(lens.GetObjectTypeSettings(api.Editors.NCE.ObjectType.StandardLens));lens.ZPosition=1;lens.Material='N-BK7'
    pars(lens,[0,0,10,10,1,0,0,10,10])
    detector=n.GetObjectAt(3);detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorRectangle));detector.ZPosition=3;detector.Material='ABSORB'
    pars(detector,[10,10,1,1,0,0,0,0,0,0,0,-90,90,-90,90,0,0])
    for polarized in (False,True):
        for split in (False,True):
            trace=s.Tools.OpenNSCRayTrace()
            try:
                trace.UsePolarization=polarized;trace.SplitNSCRays=split;trace.ScatterNSCRays=False;trace.IgnoreErrors=False;trace.SaveRays=False
                trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,actualPolarized=trace.UsePolarization,actualSplit=trace.SplitNSCRays)
            finally:trace.Close()
            ok,power=n.GetDetectorData(3,0,0,0.)
            if not ok:raise RuntimeError('Native detector unavailable')
            records.append(dict(polarized=polarized,split=split,power=power,status=status))
    s.SaveAs(str(out/'plate.zmx'));(out/'native-splitting.json').write_text(json.dumps(records,indent=2),encoding='utf8')
    print(json.dumps(records),flush=True)
finally:
    if app is not None:app.CloseApplication()

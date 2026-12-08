"""Independent one-ray detector controls in a hidden native API session."""
import json
from pathlib import Path
import sys
repo=Path(sys.argv[1]);output=Path(sys.argv[2])
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
app=api.ZOSAPI_Connection().CreateNewApplication()
if app is None:raise RuntimeError('Independent native server unavailable')
try:
    if not app.IsValidLicenseForAPI:raise RuntimeError('Native API license unavailable')
    app.ShowChangesInUI=False
    system=app.PrimarySystem;system.New(False);system.MakeNonSequential()
    system.SystemData.Wavelengths.GetWavelength(1).Wavelength=.55
    nce=system.NCE
    while nce.NumberOfObjects<2:nce.InsertNewObjectAt(nce.NumberOfObjects+1)
    source=nce.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
    detector=nce.GetObjectAt(2);detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorRectangle))
    def parameters(obj,values):
        for index,value in enumerate(values,1):
            cell=obj.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(index)))
            if str(cell.DataType)=='Integer':cell.IntegerValue=int(value)
            else:cell.DoubleValue=float(value)
    parameters(source,[1,1,1,1,0,0,0,1,0]);source.ZPosition=-10
    parameters(detector,[2,2,2,2,0,0,0,0,0,1,0,-90,90,-90,90,0,0]);detector.Material='ABSORB'
    results=[]
    for interpolate in (False,True):
        detector.TypeData.UsePixelInterpolation=interpolate
        for x,y in ((0,0),(-1,-1),(1.5,0),(2,0),(2.1,0)):
            source.XPosition=x;source.YPosition=y
            trace=system.Tools.OpenNSCRayTrace()
            try:
                trace.SplitNSCRays=False;trace.UsePolarization=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False;trace.SaveRays=False
                trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                if not trace.Succeeded or trace.DeadRayErrors:raise RuntimeError(str(trace.ErrorMessage))
            finally:trace.Close()
            flux=nce.GetAllDetectorDataSafe(2,0);ok,hits=nce.GetDetectorData(2,-3,0,0.)
            results.append(dict(interpolate=interpolate,x=x,y=y,hits=hits,flux=[float(v) for v in flux],shape=[flux.GetLength(0),flux.GetLength(1)]))
    system.SaveAs(str(output/'native-detector-interpolation.zmx'))
    (output/'native-detector-interpolation.json').write_text(json.dumps(results,indent=2),encoding='utf8')
    print(json.dumps(results,indent=2))
finally:app.CloseApplication()

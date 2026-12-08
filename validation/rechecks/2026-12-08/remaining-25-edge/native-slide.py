"""Owned hidden native slide controls, actual bitmap and all original wavelengths."""
import json,sys,math
from pathlib import Path
from PIL import Image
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
    source=n.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
    pars(source,[1,1,1,1,0,0,0,1,0]);source.ZPosition=-1
    slide=n.GetObjectAt(2);slide.ChangeType(slide.GetObjectTypeSettings(api.Editors.NCE.ObjectType.Slide))
    slide.Comment='Alex200.BMP';pars(slide,[12,1]);slide.Material=''
    detector=n.GetObjectAt(3);detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorRectangle))
    detector.ZPosition=1;detector.Material='ABSORB';pars(detector,[20,20,1,1,0,0,0,0,0,0,0,-90,90,-90,90,0,0])
    bitmap=Image.open(repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Objects/Bitmaps/Alex200.BMP').convert('RGB')
    for x,y in [(0,0),(-3,-2),(3,2),(-5,3),(5,-3)]:
        source.XPosition=x;source.YPosition=y
        for wave in [.38,.4,.45,.465,.4861327,.5,.535,.55,.5875618,.6,.606,.6562725,.65,.7,.75,1.]:
            s.SystemData.Wavelengths.GetWavelength(1).Wavelength=wave
            trace=s.Tools.OpenNSCRayTrace()
            try:
                trace.UsePolarization=False;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
                trace.SaveRays=False;trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
            finally:trace.Close()
            ok,power=n.GetDetectorData(3,0,0,0.)
            records.append(dict(x=x,y=y,wave=wave,power=power,status=status))
    s.SaveAs(str(out/'slide-control.zmx'))
    (out/'native-slide-spectrum.json').write_text(json.dumps(dict(shape=bitmap.size,rows=records),indent=2),encoding='utf8')
    print('DONE controls',len(records),flush=True)
finally:
    if app is not None:app.CloseApplication()

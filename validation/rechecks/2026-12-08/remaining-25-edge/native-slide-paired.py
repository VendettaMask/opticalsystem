"""Same incident rays through the original mask, lens and detector; scattering-off control."""
import json,sys,tempfile,shutil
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
    original=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/Slide sample.ZMX'
    with tempfile.TemporaryDirectory(prefix='slide-paired-') as scratch:
        copied=Path(scratch)/original.name;shutil.copyfile(original,copied)
        if not s.LoadFile(str(copied),False):raise RuntimeError('Original load failed')
        source=s.NCE.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
        for index,value in enumerate([1,1,1,1,0,0,0,1,0],1):
            cell=source.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(index)))
            if str(cell.DataType)=='Integer':cell.IntegerValue=int(value)
            else:cell.DoubleValue=float(value)
        for number,(x,y,wave) in enumerate([(0,0,1),(-3,-2,1),(3,2,2),(-5,3,3),(5,-3,2)]):
            source.XPosition=x;source.YPosition=y;source.GetObjectCell(api.Editors.NCE.ObjectColumn.Par4).IntegerValue=wave
            s.SaveAs(str(out/f'control-{number}.zmx'))
            path=out/f'control-{number}.zrd';trace=s.Tools.OpenNSCRayTrace()
            try:
                trace.UsePolarization=False;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
                trace.SaveRays=True;trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
                trace.SaveRaysFile=path.name;trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                if not trace.Succeeded or trace.DeadRayErrors!=0:raise RuntimeError('Native paired trace failed')
            finally:trace.Close()
            reader=s.Tools.OpenRayDatabaseReader()
            try:
                reader.ZRDFile=str(path);reader.RunAndWaitForCompletion();data=reader.GetResults()
                def read(name):
                    method=next(m for m in data.GetType().GetMethods() if m.Name==name);parameters=method.GetParameters()
                    values=getattr(data,name)(*[System.Activator.CreateInstance(p.ParameterType.GetElementType()) for p in parameters])
                    return bool(values[0]),{p.Name:(str(v) if v is not None and p.ParameterType.GetElementType().IsEnum else v) for p,v in zip(parameters,values[1:])}
                rays=[]
                while True:
                    valid,ray=read('ReadNextResult')
                    if not valid:break
                    segments=[]
                    while True:
                        valid,seg=read('ReadNextSegmentFull')
                        if not valid:break
                        segments.append(seg)
                    rays.append(dict(ray=ray,segments=segments))
                records.append(dict(x=x,y=y,waveNumber=wave,wave=s.SystemData.Wavelengths.GetWavelength(wave).Wavelength,rays=rays,
                    scattering=False,fullOriginalReference=False))
                (out/'native-slide-paired.json').write_text(json.dumps(records,indent=2),encoding='utf8');print('DONE',number,flush=True)
            finally:reader.Close()
finally:
    if app is not None:app.CloseApplication()

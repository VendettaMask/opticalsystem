"""Recover the effective BK7 internal transmission from pairs of independent plate lengths."""
import sys,math,json,hashlib,struct,tempfile
from pathlib import Path
out=Path(__file__).resolve().parent
repo=out.parents[4]
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
def read(data,name):
    m=next(m for m in data.GetType().GetMethods() if m.Name==name);ps=m.GetParameters()
    v=getattr(data,name)(*[System.Activator.CreateInstance(p.ParameterType.GetElementType()) for p in ps])
    return bool(v[0]),{p.Name:(str(x) if x is not None and p.ParameterType.GetElementType().IsEnum else x) for p,x in zip(ps,v[1:])}
def pars(obj,values):
    for i,v in enumerate(values,1):
        c=obj.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
        if str(c.DataType)=='Integer':c.IntegerValue=int(v)
        else:c.DoubleValue=float(v)
agf=Path.home()/'Documents/Zemax/Glasscat/SCHOTT.AGF'
raw=agf.read_bytes()
text=raw.decode('utf-16' if raw[:2] in (b'\xff\xfe',b'\xfe\xff') else 'latin1')
it=[line for line in text.split('NM BK7 ',1)[1].split('\nNM ',1)[0].splitlines() if line.startswith('IT ')]
report=dict(catalog=agf.name,sha256=hashlib.sha256(raw).hexdigest(),material='BK7',internalTransmissionRows=it,records=[])
scratch=tempfile.TemporaryDirectory(prefix='nsc-plate-probe-');work=Path(scratch.name)
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False;s=app.PrimarySystem;s.New(False);s.MakeNonSequential();n=s.NCE
    while n.NumberOfObjects<3:n.InsertNewObjectAt(n.NumberOfObjects+1)
    source=n.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay));pars(source,[1,1,1,1,0,0,0,1,0])
    source.SourcesData.RandomPolarization=False;source.SourcesData.Jx=.6;source.SourcesData.Jy=.8;source.SourcesData.XPhase=0;source.SourcesData.YPhase=45
    lens=n.GetObjectAt(2);lens.ChangeType(lens.GetObjectTypeSettings(api.Editors.NCE.ObjectType.StandardLens));lens.ZPosition=1;lens.Material='BK7'
    detector=n.GetObjectAt(3);detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorRectangle));detector.ZPosition=40;detector.Material='ABSORB'
    pars(detector,[10,10,1,1,0,0,0,0,0,0,0,-90,90,-90,90,0,0])
    s.SaveAs(str(work/'plate.zmx'))
    for wave in [.55,.54,.57,.78,.95]:
        s.SystemData.Wavelengths.GetWavelength(1).Wavelength=wave
        for thickness in [1.,9.5,26.]:
            pars(lens,[0,0,10,10,thickness,0,0,10,10])
            trace=s.Tools.OpenNSCRayTrace()
            try:
                trace.UsePolarization=True;trace.SplitNSCRays=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
                trace.SaveRays=True;trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
                trace.SaveRaysFile='plate.zrd';trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
                assert status['succeeded'] and status['errors']==0
            finally:trace.Close()
            reader=s.Tools.OpenRayDatabaseReader()
            try:
                reader.ZRDFile=str(work/'plate.zrd');reader.RunAndWaitForCompletion();data=reader.GetResults()
                valid,ray=read(data,'ReadNextResult');segments=[]
                assert valid
                while True:
                    valid,segment=read(data,'ReadNextSegmentFull')
                    if not valid:break
                    segments.append(segment)
                assert len(segments)==4 and segments[2]['insideOf']==2 and abs(segments[2]['pathLength']-thickness)<1e-12
            finally:reader.Close()
            report['records'].append(dict(wave=wave,thickness=thickness,ray=ray,status=status,segments=segments))
            (out/'native-plate.json').write_text(json.dumps(report,indent=2),encoding='utf-8')
            print('DONE',wave,thickness,segments[2]['intensity'],flush=True)
finally:
    if app is not None:app.CloseApplication()
    scratch.cleanup()

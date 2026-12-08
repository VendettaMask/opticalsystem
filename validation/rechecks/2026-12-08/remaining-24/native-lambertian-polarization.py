"""Inspect actual polarized fields before and after scalar Lambertian scattering."""
import json,sys,re
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
app=api.ZOSAPI_Connection().CreateNewApplication();records=[]
def pars(obj,values):
    for i,v in enumerate(values,1):
        c=obj.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
        if str(c.DataType)=='Integer':c.IntegerValue=int(v)
        else:c.DoubleValue=float(v)
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    for shape in ('mirror','glass'):
        s.New(False);s.MakeNonSequential();n=s.NCE
        while n.NumberOfObjects<3:n.InsertNewObjectAt(n.NumberOfObjects+1)
        source=n.GetObjectAt(1);source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay));source.ZPosition=-1
        pars(source,[1,3,1,1,0,.15,.1,1,0]);source.SourcesData.RandomPolarization=False;source.SourcesData.Jx=.6;source.SourcesData.Jy=.8
        source.SourcesData.XPhase=0;source.SourcesData.YPhase=45
        surface=n.GetObjectAt(2)
        if shape=='mirror':
            surface.ChangeType(surface.GetObjectTypeSettings(api.Editors.NCE.ObjectType.Rectangle));pars(surface,[5,5]);surface.Material='MIRROR'
        else:
            surface.ChangeType(surface.GetObjectTypeSettings(api.Editors.NCE.ObjectType.StandardLens));pars(surface,[0,0,5,5,1,0,0,5,5]);surface.Material='N-BK7'
        detector=n.GetObjectAt(3);detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorPolar));pars(detector,[180,10,19,36,0]);detector.Material='ABSORB'
        path=out/(shape+'.zmx');s.SaveAs(str(path));raw=path.read_bytes();encoding='utf-16' if raw.startswith((b'\xff\xfe',b'\xfe\xff')) else 'utf-8';text=raw.decode(encoding)
        obj=0;lines=[]
        for line in text.splitlines():
            if line.strip().startswith('NSOH '):obj+=1
            face='0' if shape=='mirror' else '1'
            if obj==2 and re.match(r'\s*NSCS 2 '+face+r' ',line):line='  NSCS 2 '+face+' 1 .4 0 1 0 0 0 0'
            lines.append(line)
        path.write_text('\n'.join(lines)+'\n',encoding=encoding);s.LoadFile(str(path),False)
        trace=s.Tools.OpenNSCRayTrace()
        try:
            trace.SplitNSCRays=True;trace.UsePolarization=True;trace.ScatterNSCRays=True;trace.IgnoreErrors=False;trace.SaveRays=True
            trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData');trace.SaveRaysFile=shape+'.zrd'
            trace.ClearDetectors(0);trace.RunAndWaitForCompletion();status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors)
        finally:trace.Close()
        reader=s.Tools.OpenRayDatabaseReader()
        try:
            reader.ZRDFile=str(out/(shape+'.zrd'));reader.RunAndWaitForCompletion();result=reader.GetResults();rays=[]
            def read(name):
                m=next(m for m in result.GetType().GetMethods() if m.Name==name);p=m.GetParameters()
                values=getattr(result,name)(*[System.Activator.CreateInstance(v.ParameterType.GetElementType()) for v in p])
                return bool(values[0]),{v.Name:(str(x) if x is not None and v.ParameterType.GetElementType().IsEnum else x) for v,x in zip(p,values[1:])}
            while True:
                valid,r=read('ReadNextResult')
                if not valid:break
                segments=[]
                while True:
                    valid,seg=read('ReadNextSegmentFull')
                    if not valid:break
                    segments.append(seg)
                rays.append(dict(ray=r,segments=segments))
        finally:reader.Close()
        records.append(dict(shape=shape,status=status,rays=rays));(out/'native-lambertian-polarization.json').write_text(json.dumps(records,indent=2),encoding='utf8');print('DONE',shape,flush=True)
finally:
    if app is not None:app.CloseApplication()

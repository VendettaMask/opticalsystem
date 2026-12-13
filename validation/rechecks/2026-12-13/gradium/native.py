"""Independent reference on exact copies and controlled edits, using only OpticStudio's verified factory distribution."""
from pathlib import Path
import hashlib, json, sys, tempfile, gzip
out=Path(__file__).resolve().parent
sys.path.insert(0,str(out.parents[3]/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
factory=Path(r'D:\Program Files\ANSYS Inc\v261\Zemax OpticStudio\ZemaxData')
docs=Path.home()/'Documents/Zemax'
def sha(data):return hashlib.sha256(data).hexdigest().upper()
model=Path('DLL/GradientIndex/GRADIUM.dll')
expected='88D6E50C900ADD248EA46E39D6E81F2004C21DDD237F9C8AB1CD87D10486285D'
assert sha((factory/model).read_bytes())==sha((docs/model).read_bytes())==expected
source=docs/'Samples/Non-sequential/GRINs/Gradium NSC.ZMX'
raw=source.read_bytes()
assert sha(raw)=='E972F905585D2182D86BCA55F4F1F56A500164AC0C696DAA736910EB5E98D925'
coatings=sha((docs/'Coatings/COATING.DAT').read_bytes())
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
result=dict(sha=sha(raw),factory=expected,sets=[])
result['profile']=sha((docs/'Glasscat/PROFILE.GRD').read_bytes())
def save():
    (out/'native.json').write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf-8')
def describe(obj, count):
    keys=api.Editors.NCE.ObjectColumn
    cells=[obj.GetObjectCell(getattr(keys,'Par'+str(i))) for i in range(1,count+1)]
    return dict(kind=str(obj.Type),position=[obj.XPosition,obj.YPosition,obj.ZPosition],
                parameters=[dict(header=c.Header,value=str(c.Value)) for c in cells])
def trace(s,directory):
    trace=s.Tools.OpenNSCRayTrace()
    zrd=directory/'gradium.zrd'
    try:
        trace.SplitNSCRays=False;trace.UsePolarization=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
        trace.SaveRays=True;trace.SaveRaysFile=zrd.name
        trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
        trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
        status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
    finally:trace.Close()
    reader=s.Tools.OpenRayDatabaseReader()
    try:
        reader.ZRDFile=str(zrd);reader.RunAndWaitForCompletion();r=reader.GetResults()
        def read(name):
            m=next(m for m in r.GetType().GetMethods() if m.Name==name);p=m.GetParameters()
            values=getattr(r,name)(*[System.Activator.CreateInstance(v.ParameterType.GetElementType()) for v in p])
            return bool(values[0]),{v.Name:(str(x) if x is not None and v.ParameterType.GetElementType().IsEnum else x) for v,x in zip(p,values[1:])}
        rays=[]
        while True:
            valid,ray=read('ReadNextResult')
            if not valid:break
            if len(rays)>=5:break
            segments=[]
            while True:
                valid,seg=read('ReadNextSegmentFull')
                if not valid:break
                segments.append(seg)
            if not any(prev['hits']==segments for prev in rays):
                rays.append(dict(ray=ray,hits=segments,count=1))
            else:
                next(prev for prev in rays if prev['hits']==segments)['count']+=1
        return dict(status=status,rays=rays)
    finally:reader.Close()
(out/'build').mkdir(exist_ok=True)
folder=out/'native'
if __name__=='__main__':
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        result['version']=[app.ZOSMajorVersion,app.ZOSMinorVersion]
        system=app.PrimarySystem
        for name in ('original','edited'):
            directory=Path(folder)/name
            directory.mkdir(exist_ok=True)
            path=directory/source.name
            text=raw.decode('utf-16')
            if name=='edited':
                text=text.replace('NSOG 2 1.000000000000E+00','NSOG 2 1.100000000000E+00')
            path.write_bytes(raw if name=='original' else text.encode('utf-16'))
            digest=sha(path.read_bytes())
            assert (digest==sha(raw))==(name=='original')
            assert system.LoadFile(str(path),False)
            capture=trace(system,directory)
            capture['grin']=describe(system.NCE.GetObjectAt(2),9)
            result['sets'].append(dict(name=name,sha=digest,**capture))
            save()
            print(name,capture['status'],len(capture['rays']),sum(r['count'] for r in capture['rays']),flush=True)
    finally:
        if app:app.CloseApplication()
assert source.read_bytes()==raw
result['closed']=True
save()
(out/'native.json.gz').write_bytes(gzip.compress((out/'native.json').read_bytes(),compresslevel=5,mtime=0))

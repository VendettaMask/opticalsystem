"""Independent reference on exact copies and controlled edits, using only OpticStudio's verified factory distribution."""
from pathlib import Path
import hashlib, json, sys, tempfile, math
out=Path(__file__).resolve().parent
sys.path.insert(0,str(out.parents[3]/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
factory=Path(r'D:\Program Files\ANSYS Inc\v261\Zemax OpticStudio\ZemaxData')
docs=Path.home()/'Documents/Zemax'
def sha(data):return hashlib.sha256(data).hexdigest().upper()
model=Path('DLL/GradientIndex/grin1.DLL')
expected='571AAA551367285DB4C6820868A3A70B6CD70518CCE565279771DBE7078C64DD'
assert sha((factory/model).read_bytes())==sha((docs/model).read_bytes())==expected
source=docs/'Samples/Non-sequential/Geometry Creation/Array Example 2-  an array of GRIN lenses.ZMX'
raw=source.read_bytes()
assert sha(raw)=='3A3E4A52C36A07C4D78CF748682CB8D10514BB60CD6705EEF24821E08CDF734D'
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
result=dict(sha=sha(raw),factory=expected,sets=[])
boundary = '--boundary' in sys.argv
def save():
    (out/('boundary-native.json' if boundary else 'native.json')).write_text(json.dumps(result,indent=2),encoding='utf-8')
def describe(obj, count):
    keys=api.Editors.NCE.ObjectColumn
    cells=[obj.GetObjectCell(getattr(keys,'Par'+str(i))) for i in range(1,count+1)]
    return dict(kind=str(obj.Type),position=[obj.XPosition,obj.YPosition,obj.ZPosition],
                parameters=[dict(header=c.Header,value=str(c.Value)) for c in cells])
def trace(s,directory):
    trace=s.Tools.OpenNSCRayTrace()
    zrd=directory/'array.zrd'
    try:
        trace.SplitNSCRays=False;trace.UsePolarization=False;trace.ScatterNSCRays=False;trace.IgnoreErrors=False
        trace.SaveRays=True;trace.SaveRaysFile=zrd.name
        trace.ZRDFormat=System.Enum.Parse(trace.ZRDFormat.GetType(),'UncompressedFullData')
        trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
        status=dict(succeeded=trace.Succeeded,errors=trace.DeadRayErrors,message=str(trace.ErrorMessage))
        assert status['succeeded'] and status['errors']==0,status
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
            assert len(rays)<20
            segments=[]
            while True:
                valid,seg=read('ReadNextSegmentFull')
                if not valid:break
                segments.append(seg)
            rays.append(dict(ray=ray,hits=segments))
        return dict(status=status,rays=rays)
    finally:reader.Close()
(out/'build').mkdir(exist_ok=True)
with tempfile.TemporaryDirectory(dir=out/'build') as folder:
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        result['version']=[app.ZOSMajorVersion,app.ZOSMinorVersion]
        system=app.PrimarySystem
        for name,a,step in [('original',-.5,.1),('edited',-.35,.1),('fine',-.5,.05)]:
            if boundary and name!='original': continue
            directory=Path(folder)/name
            directory.mkdir()
            path=directory/source.name
            text=raw.decode('utf-16')
            if a!=-.5:
                text=text.replace('NSOG 2 -5.000000000000E-01','NSOG 2 -3.500000000000E-01')
            if step!=.1:
                text=text.replace('NSOG 0 1.000000000000E-01','NSOG 0 5.000000000000E-02')
            path.write_bytes(raw if name=='original' else text.encode('utf-16'))
            digest=sha(path.read_bytes())
            assert (digest==sha(raw))==(name=='original')
            assert system.LoadFile(str(path),False)
            if boundary:
                first=system.NCE.GetObjectAt(1)
                first.XPosition=-2.;first.ZPosition=2.;first.TiltAboutX=0.;first.TiltAboutY=90.
                last=system.NCE.GetObjectAt(4)
                last.ZPosition=6.;last.TiltAboutX=170.
            capture=trace(system,directory)
            capture['lens']=describe(system.NCE.GetObjectAt(2),3)
            capture['array']=describe(system.NCE.GetObjectAt(3),19)
            result['sets'].append(dict(name=name,a=a,step=step,sha=digest,**capture))
            save()
            print(name,[len(r['hits']) for r in capture['rays']],flush=True)
    finally:
        if app:app.CloseApplication()
assert source.read_bytes()==raw
result['closed']=True
save()


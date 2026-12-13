"""Error-ray diagnostics in an independent API session. Original source files stay untouched."""
from pathlib import Path
import sys, json, struct, collections, time, tempfile, gzip
here=Path(__file__).resolve().parent
sys.path.insert(0,str(here.parent/'boolean-scatter'))
from common import *
source=assets/'Sources/led_model.ZMX'
def save(name,data): (here/(name+'.json')).write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf-8')
def examine(s,path,n=2):
    reader=s.Tools.OpenRayDatabaseReader()
    try:
        reader.ZRDFile=str(path);reader.RunAndWaitForCompletion();z=reader.GetResults()
        def read(method):
            p=next(m for m in z.GetType().GetMethods() if m.Name==method).GetParameters()
            for v in p:
                ty=v.ParameterType.GetElementType()
                if ty.IsEnum:
                    save('enum-'+v.Name,{a:int(System.Convert.ToInt64(System.Enum.Parse(ty,a))) for a in System.Enum.GetNames(ty)})
            fn=getattr(z,method);args=[System.Activator.CreateInstance(v.ParameterType.GetElementType()) for v in p]
            def get():
                a=fn(*args)
                if not a[0]:return None
                return {v.Name:(str(x) if v.ParameterType.GetElementType().IsEnum else x) for v,x in zip(p,a[1:])}
            return get
        ray=read('ReadNextResult');seg=read('ReadNextSegmentFull')
        out=[]
        for _ in range(n):
            row=ray()
            if not row:break
            segments=[seg() for _ in range(row['numSegments'])]
            out.append(dict(ray=row,segments=segments))
        return out
    finally:reader.Close()
def capture(s,tmp,key,count=None,filterstr=None,strict=False):
    obj=s.NCE.GetObjectAt(3);cell=obj.GetObjectCell(api.Editors.NCE.ObjectColumn.Par2)
    if count:cell.IntegerValue=count
    path=tmp/(key+'.ZRD')
    rays=cell.IntegerValue
    tool=s.Tools.OpenNSCRayTrace()
    try:
        tool.SplitNSCRays=True;tool.UsePolarization=True;tool.ScatterNSCRays=True;tool.IgnoreErrors=not strict
        tool.SaveRays=filterstr is not None
        if tool.SaveRays:
            tool.SaveRaysFile=path.name;tool.ZRDFormat=System.Enum.Parse(tool.ZRDFormat.GetType(),'UncompressedFullData')
            if filterstr:
                if not hasattr(tool,'Filter'):return dict(keys=dir(tool))
                tool.Filter=filterstr
        if key=='sample':save('api',dict(properties=properties(tool),keys=dir(tool)))
        start=time.perf_counter()
        tool.ClearDetectors(0);tool.RunAndWaitForCompletion()
        status=dict(key=key,count=rays,errorPower=tool.DeadRayErrors,threshold=tool.DeadRayThreshold,progress=tool.Progress,sourcePower=tool.GetTotalRayEnergy(),
            ignoreErrors=tool.IgnoreErrors,saveRays=tool.SaveRays,filter=str(getattr(tool,'Filter',None)),success=tool.Succeeded,
            error=str(tool.ErrorMessage),seconds=time.perf_counter()-start)
    finally:tool.Close()
    if path.exists():
        status['size']=path.stat().st_size
        with path.open('rb')as f:status['head']=list(struct.unpack('<iii',f.read(12)))if status['size']>=12 else []
        if status['size']>12:
            data=examine(s,path,2)
            save(key+'-preview',data)
            if status['size']<350*1024**2:
                with path.open('rb')as src,(here/(key+'.zrd')).open('wb')as dst:
                    while chunk:=src.read(1024**2):dst.write(chunk)
        else:status['size']=0
    if filterstr is None or rays==1000000 or key=='sample':
        grid=[];dtype=System.Enum.ToObject(api.Editors.NCE.PolarDetectorDataType,1)
        for pixel in range(1,181*180+1):
            ok,x=s.NCE.GetPolarDetectorData(4,pixel,dtype,0.)
            assert ok
            grid.append(x)
        status['detectorPower']=sum(grid)
        (here/(key+'-power.bin.gz')).write_bytes(gzip.compress(struct.pack('<%sd'%len(grid),*grid),mtime=0))
    print(status,flush=True)
    return status
def probe(app,s,tmp):
    data=dict(version=[app.ZOSMajorVersion,app.ZOSMinorVersion],file=source.name,sha=sha(source),cases={})
    pp=tmp/'model.ZMX';pp.write_bytes(source.read_bytes())
    def test(k,*args,**kwargs):
        assert s.LoadFile(str(pp),False)
        data['cases'][k]=q=capture(s,tmp,k,*args,**kwargs)
        save('native',data);return q
    test('sample',512,'')
    errors=test('error_sample',10000,'E')
    if errors.get('success') and 12<errors.get('size',0)<4e6:
        test('error_full',None,'E')
    elif errors.get('size',0)==0 or 'keys'in errors:
        test('sample2',8192,'')
    test('strict',None,None,True)
    test('ordinary')
    # Auxiliary repeat with higher intersection and segment budgets. Original stays unchanged.
    pp.write_text(decode(source.read_bytes()).replace('NSCD 100 5000 ','NSCD 500 10000 '),encoding='utf-16',newline='')
    test('higher-budget')
    assert sha(source)==data['sha']
def run(fn):
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app is not None and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        with tempfile.TemporaryDirectory(dir=here)as tmp:fn(app,app.PrimarySystem,Path(tmp))
    finally:
        if app is not None:app.CloseApplication()
if __name__=='__main__':run(probe)

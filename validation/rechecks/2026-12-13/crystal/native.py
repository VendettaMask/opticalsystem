from pathlib import Path
import sys, json, hashlib, re,tempfile
here=Path(__file__).resolve().parent
sys.path.insert(0,str(here.parent/'boolean-scatter'))
from common import *
assets=assets/'Birefringence'
def dump(name,data):(here/(name+'.json')).write_text(json.dumps(data,indent=2,ensure_ascii=False),encoding='utf-8')
def trace(s,tmp,key,settings,src,count,det):
    cell=s.NCE.GetObjectAt(src).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2)
    original=cell.IntegerValue
    if count:cell.IntegerValue=count
    tool=s.Tools.OpenNSCRayTrace()
    zrd=key+'.ZRD'
    try:
        tool.SplitNSCRays=bool(settings[7]);tool.UsePolarization=bool(settings[9]);tool.ScatterNSCRays=bool(settings[8]);tool.IgnoreErrors=False
        tool.SaveRays=count>0
        if count:
            tool.SaveRaysFile=zrd;tool.ZRDFormat=System.Enum.Parse(tool.ZRDFormat.GetType(),'UncompressedFullData')
        tool.ClearDetectors(0);tool.RunAndWaitForCompletion()
        data=dict(key=key,configured=original,launched=count or original,success=tool.Succeeded,errors=tool.DeadRayErrors,message=str(tool.ErrorMessage),detectors={})
    finally:tool.Close()
    for d in det:
        o=s.NCE.GetObjectAt(d)
        px,py=[o.GetObjectCell(c).IntegerValue for c in (api.Editors.NCE.ObjectColumn.Par3,api.Editors.NCE.ObjectColumn.Par4)]
        if str(o.Type)=='DetectorColor':
            if count:continue
            grid=[]
            for i in range(px*py):
                ok,p=s.NCE.GetColorDetectorData(d,i+1,False,1,0,0,0.)
                assert ok
                grid.append(p)
        else:grid=[float(v)for v in s.NCE.GetAllDetectorDataSafe(d,0)]
        data['detectors'][d]=dict(width=px,height=py,power=sum(grid))
        if not count: dump(f'{key}-{d}',grid)
    print(data,flush=True)
    if not count:return data
    reader=s.Tools.OpenRayDatabaseReader()
    try:
        reader.ZRDFile=str(tmp/zrd);reader.RunAndWaitForCompletion();z=reader.GetResults()
        def read(method):
            p=next(m for m in z.GetType().GetMethods() if m.Name==method).GetParameters()
            fn=getattr(z,method);args=[System.Activator.CreateInstance(v.ParameterType.GetElementType()) for v in p]
            def get():
                a=fn(*args)
                if not a[0]:return None
                return {v.Name:(str(x) if v.ParameterType.GetElementType().IsEnum else x) for v,x in zip(p,a[1:])}
            return get
        ray=read('ReadNextResult');seg=read('ReadNextSegmentFull')
        data['rays']=[]
        while (row:=ray()):
            segments=[seg() for _ in range(row['numSegments'])]
            data['rays'].append(dict(ray=row,segments=segments))
    finally:reader.Close()
    dump(key+'-rays',data)
    data['rays']=len(data['rays'])
    return data
def probe(s,text,tmp,ref):
    report=dict(version=ref['zosVersion'],cases={})
    for k,filename,num in [('disp','Extraordinary*',8),('cube','Imaging*',32),('prism','Wollaston*',1)]:
        src=next(assets.glob(filename))
        raw=src.read_bytes()
        text=decode(raw)
        pp=tmp/(k+'.ZMX');pp.write_bytes(raw)
        settings=list(map(float,re.search(r'NSCD [^\r\n]+',text)[0].split()[1:]))
        rows=re.split(r'\bNSOH ',text)[1:]
        det=[i for i,r in enumerate(rows,1) if r.startswith(('NSC_DETE ','NSC_DETC '))]
        report['cases'][k]=entry=dict(source=src.name,sha=sha(src),settings=settings)
        assert s.LoadFile(str(pp),False)
        for j,row in enumerate(rows,1):
            if 'NSBR ' in row or 'NSC_SLID ' in row:
                obj=s.NCE.GetObjectAt(j)
                print(k,j,[x for x in dir(obj) if 'bir' in x.lower() or 'cryst' in x.lower()],flush=True)
                faces=obj.CoatScatterData
                entry['faces'+str(j)]=[properties(faces.GetFaceData(i))for i in range(faces.NumberOfFaces)]
        entry['test']=trace(s,tmp,k,settings,1,num,det)
        assert sha(src)==sha(pp)
        dump('report',report)
    for k,entry in report['cases'].items():
        pp=tmp/(k+'.ZMX')
        assert s.LoadFile(str(pp),False)
        rows=re.split(r'\bNSOH ',decode(pp.read_bytes()))[1:]
        det=[i for i,r in enumerate(rows,1) if r.startswith(('NSC_DETE ','NSC_DETC '))]
        entry['full']=trace(s,tmp,k,entry['settings'],1,0,det)
        dump('report',report)
if __name__=='__main__':run(probe)

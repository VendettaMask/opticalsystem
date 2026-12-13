"""Capture the actual first ZRD launch segments from independent temporary copies."""
from common import *
def cases():
    for f in sorted(assets.rglob('*.zmx')):
        try: text=decode(f.read_bytes())
        except UnicodeDecodeError:continue
        sources={}
        rows=re.split(r'\bNSOH ',text)[1:]
        for i,obj in enumerate(rows,1):
            if not obj.startswith('NSC_SRCE '):continue
            pol=re.search(r'\bNSCS 6 [^\r\n]+',obj)
            if pol and len(pol[0].split())>11 and pol[0].split()[11]=='1':
                sources[i]=dict(pose=list(map(float,re.search(r'NSOP [^\r\n]+',obj)[0].split()[1:7])),
                    parameters=[float(v) for v in re.findall(r'\bNSOD \d+ ([^ ]+)',obj)])
        if sources:
            yield f,sources,[i for i,o in enumerate(rows,1) if o.startswith(('NSC_DETE ','NSC_DETC '))],list(map(float,re.search(r'NSCD [^\r\n]+',text)[0].split()[1:]))
def trace_run(s,tmp,name,src,det,settings,full=False):
    n=s.NCE
    if not full:
        for idx in src:
            count=n.GetObjectAt(idx).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2)
            assert count.IntegerValue==int(src[idx]['parameters'][1])
            count.IntegerValue=64
    tr=s.Tools.OpenNSCRayTrace()
    zrd=name+'.zrd'
    try:
        tr.SplitNSCRays=bool(settings[7]);tr.ScatterNSCRays=bool(settings[8]);tr.UsePolarization=bool(settings[9]);tr.IgnoreErrors=False
        tr.SaveRays=not full
        if not full:
            tr.SaveRaysFile=zrd
            tr.ZRDFormat=System.Enum.Parse(tr.ZRDFormat.GetType(),'UncompressedFullData')
        tr.ClearDetectors(0);tr.RunAndWaitForCompletion()
        result=dict(success=tr.Succeeded,errors=tr.DeadRayErrors,message=str(tr.ErrorMessage),detectors={})
    finally:tr.Close()
    for i in det:
        ok,p=n.GetDetectorData(i,0,0,0.)
        if not ok:continue
        result['detectors'][i]=p
        if full:
            grid=n.GetAllDetectorDataSafe(i,0)
            (out/f'{name}-{i}.json').write_text(json.dumps([float(v) for v in grid]))
    print(name,full,result,flush=True)
    if full:return result
    reader=s.Tools.OpenRayDatabaseReader()
    try:
        reader.ZRDFile=str(tmp/zrd);reader.RunAndWaitForCompletion()
        z=reader.GetResults()
        def method(name):
            m=next(m for m in z.GetType().GetMethods() if m.Name==name)
            p=m.GetParameters()
            return getattr(z,name),[System.Activator.CreateInstance(v.ParameterType.GetElementType()) for v in p],{v.Name:i for i,v in enumerate(p,1)}
        readRay,pRay,idx=method('ReadNextResult')
        readSeg,pSeg,seg=method('ReadNextSegmentFull')
        launches=[]
        while True:
            ray=readRay(*pRay)
            if not ray[0]:break
            a=readSeg(*pSeg)
            assert a[0]
            launches.append([a[seg[k]] for k in ['hitObj','x','y','z','l','m','n','intensity']]+[ray[idx['wlUM']]])
            for _ in range(ray[idx['numSegments']]-1):readSeg(*pSeg)
        result['launches']=launches
    finally:reader.Close()
    return result
def test(s,text,tmp,report):
    report=dict(zosVersion=report['zosVersion'],cases={})
    for i,(path,src,det,settings) in enumerate(cases()):
        name='sobol'+str(i)
        fp=tmp/(name+'.ZMX')
        fp.write_bytes(path.read_bytes())
        try:
            assert s.LoadFile(str(fp),False)
            item=report['cases'][name]=dict(name=path.relative_to(assets).as_posix(),sha=sha(path),sources=src,settings=settings)
            item['test']=trace_run(s,tmp,name,src,det,settings)
            assert sha(path)==sha(fp)
        except Exception as exc:
            print(name,str(exc),flush=True)
            item['error']=str(exc)
        save('sobol-native.json',report)
if __name__=='__main__':run(test)

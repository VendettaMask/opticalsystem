from common import *
def trace(s,tmp,name,rays,scatter=True):
    n=s.NCE
    count=n.GetObjectAt(1).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2)
    assert count.IntegerValue==1000000
    if rays!=count.IntegerValue:count.IntegerValue=rays
    tr=s.Tools.OpenNSCRayTrace()
    zrd=name+'.zrd'
    try:
        tr.SplitNSCRays=True;tr.ScatterNSCRays=scatter;tr.UsePolarization=True;tr.IgnoreErrors=False
        tr.SaveRays=rays<1000000
        if tr.SaveRays:
            tr.SaveRaysFile=zrd
            tr.ZRDFormat=System.Enum.Parse(tr.ZRDFormat.GetType(),'UncompressedFullData')
        tr.ClearDetectors(0);tr.RunAndWaitForCompletion()
        result=dict(rays=rays,scatter=scatter,success=tr.Succeeded,errors=tr.DeadRayErrors,message=str(tr.ErrorMessage),detectors={})
    finally:tr.Close()
    for i in (5,6):
        ok,p=n.GetDetectorData(i,0,0,0.)
        assert ok
        result['detectors'][i]=p
        if rays==1000000:
            grid=n.GetAllDetectorDataSafe(i,0)
            (out/f'{name}-{i}.json').write_text(json.dumps([float(v) for v in grid]))
    print(name,rays,result,flush=True)
    if rays==1000000:return result
    reader=s.Tools.OpenRayDatabaseReader()
    try:
        reader.ZRDFile=str(tmp/zrd);reader.RunAndWaitForCompletion()
        z=reader.GetResults()
        def read(name):
            m=next(m for m in z.GetType().GetMethods() if m.Name==name);p=m.GetParameters()
            vals=getattr(z,name)(*[System.Activator.CreateInstance(v.ParameterType.GetElementType()) for v in p])
            return bool(vals[0]),{v.Name:(str(x) if x is not None and v.ParameterType.GetElementType().IsEnum else x) for v,x in zip(p,vals[1:])}
        results=[]
        while True:
            ok,ray=read('ReadNextResult')
            if not ok:break
            segments=[]
            while True:
                ok,seg=read('ReadNextSegmentFull')
                if not ok:break
                segments.append(seg)
            results.append(dict(ray=ray,segments=segments))
        save(name+'-rays.json',results)
    finally:reader.Close()
    return result
def probe(s,text,tmp,report):
    controls=[('original',text),('child25',edit(text,None,{3:.25})),('parent25',edit(text,{3:.25})),('clearChild',edit(text,None,{8:0})),('clearParent',edit(text,{8:0})),('clearBoth',edit(text,{8:0},{8:0})),('flag2',edit(text,None,{8:2})),('noScatter',text)]
    for name,raw in controls:
        current=tmp/(name+'.ZMX')
        current.write_bytes(source.read_bytes() if raw==text else raw.encode('utf-16'))
        assert s.LoadFile(str(current),False)
        entry=report['cases'][name]=dict(inputSha=sha(current),faces={})
        for idx in [2,4]:
            coat=s.NCE.GetObjectAt(idx).CoatScatterData
            entry['faces'][idx]=[properties(coat.GetFaceData(j)) for j in range(coat.NumberOfFaces)]
        saved=tmp/(name+'-resaved.ZMX')
        s.SaveAs(str(saved))
        entry['resaved']=[l.strip() for l in decode(saved.read_bytes()).splitlines() if re.match(r'\s*NSCS 2 \d+ 1 ',l)]
        print(name,[entry['faces'][2][1]['FaceIs'],entry['faces'][4][0]['FaceIs']],entry['resaved'],flush=True)
        save('report.json',report)
        if name=='original':
            entry['full']=trace(s,tmp,name,1000000)
            save('report.json',report)
        entry['control']=trace(s,tmp,name,16,name!='noScatter')
        save('report.json',report)
if __name__=='__main__':run(probe)

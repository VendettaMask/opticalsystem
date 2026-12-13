"""Keep every repeat in native order; no selecting a random seed or a preferred run."""
from sobol_native import *
import gzip,struct
def repeat(s,text,tmp,reference):
    report=dict(zosVersion=reference['zosVersion'],cases={})
    for i,(path,src,det,settings) in enumerate(cases()):
        if i not in (0,2,3,6,8,9):continue
        name='sobol'+str(i)
        fp=tmp/(name+'.ZMX')
        fp.write_bytes(path.read_bytes())
        assert s.LoadFile(str(fp),False)
        item=report['cases'][name]=dict(name=path.relative_to(assets).as_posix(),sha=sha(path),detectors=det,repeats=[])
        with gzip.open(out/(name+'-native.f64.gz'),'wb',compresslevel=4) as stream:
            for batch in range(5):
                run=trace_run(s,tmp,name,src,[],settings,True)
                assert run['success'] and not run['errors']
                for idx in det:
                    if i in (0,3):
                        obj=s.NCE.GetObjectAt(idx)
                        count=obj.GetObjectCell(api.Editors.NCE.ObjectColumn.Par3).IntegerValue*obj.GetObjectCell(api.Editors.NCE.ObjectColumn.Par4).IntegerValue
                        values=[]
                        for pix in range(count):
                            ok,p=s.NCE.GetColorDetectorData(idx,pix+1,False,1,0,0,0.)
                            assert ok
                            values.append(p)
                    else:
                        values=[float(v) for v in s.NCE.GetAllDetectorDataSafe(idx,0)]
                    stream.write(struct.pack('<%dd'%len(values),*values))
                    run['detectors'][idx]=dict(count=len(values),total=sum(values))
                print(name,batch,run['detectors'],flush=True)
                item['repeats'].append(run)
        assert sha(path)==sha(fp)
        save('sobol-repeat.json',report)
if __name__=='__main__':run(repeat)

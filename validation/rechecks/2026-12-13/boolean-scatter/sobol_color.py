from sobol_native import *
def full(s,text,tmp,reference):
    report=dict(zosVersion=reference['zosVersion'],cases={})
    for i,(path,src,det,settings) in enumerate(cases()):
        if i not in (0,3):continue
        name='sobol'+str(i)
        fp=tmp/(name+'.ZMX')
        fp.write_bytes(path.read_bytes())
        assert s.LoadFile(str(fp),False)
        item=report['cases'][name]=dict(name=path.relative_to(assets).as_posix(),sha=sha(path),sources=src,settings=settings)
        item['full']=trace_run(s,tmp,name,src,[],settings,True)
        for idx in det:
            obj=s.NCE.GetObjectAt(idx)
            count=obj.GetObjectCell(api.Editors.NCE.ObjectColumn.Par3).IntegerValue*obj.GetObjectCell(api.Editors.NCE.ObjectColumn.Par4).IntegerValue
            powers=[]
            for pix in range(count):
                ok,p=s.NCE.GetColorDetectorData(idx,pix+1,False,1,0,0,0.)
                assert ok
                powers.append(p)
            print(name,idx,len(powers),sum(powers),flush=True)
            item['full']['detectors'][idx]=sum(powers)
            (out/f'{name}-color-{idx}.json').write_text(json.dumps(powers))
        assert sha(path)==sha(fp)
        save('sobol-color.json',report)
if __name__=='__main__':run(full)

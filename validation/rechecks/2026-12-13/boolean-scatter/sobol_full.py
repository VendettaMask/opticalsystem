from sobol_native import *
def full(s,text,tmp,reference):
    test(s,text,tmp,reference)
    report=dict(zosVersion=reference['zosVersion'],cases={})
    for i,(path,src,det,settings) in enumerate(cases()):
        if i in (1,4,6,7):continue
        name='sobol'+str(i)
        fp=tmp/(name+'.ZMX')
        fp.write_bytes(path.read_bytes())
        assert s.LoadFile(str(fp),False)
        item=report['cases'][name]=dict(name=path.relative_to(assets).as_posix(),sha=sha(path),sources=src,settings=settings)
        if i==0:print('detector API',[key for key in dir(s.NCE) if 'detector' in key.lower()],flush=True)
        item['full']=trace_run(s,tmp,name,src,det,settings,True)
        if i in (0,3):
            for idx in det:
                row={k:list(s.NCE.GetDetectorData(idx,0,k,0.)) for k in range(-3,12)}
                print('color detector',idx,row,flush=True)
                item['color']=row
        assert sha(path)==sha(fp)
        save('sobol-full.json',report)
if __name__=='__main__':run(full)

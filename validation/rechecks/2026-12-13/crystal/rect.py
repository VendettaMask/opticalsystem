"""Full original rectangle-source detector grids and separate launch-coordinate controls."""
from native import *
def rect(s,text,tmp,ref):
    folder=assets.parent
    report=dict(version=ref['zosVersion'],cases={})
    for k,pattern in [('inter1','Interference Example 1*'),('inter3','Interference Example 3*'),('fringes','Diffraction grating fringes*')]:
        src=next(folder.rglob(pattern));raw=src.read_bytes()
        text=decode(raw)
        settings=list(map(float,re.search(r'NSCD [^\r\n]+',text)[0].split()[1:]))
        rows=re.split(r'\bNSOH ',text)[1:]
        det=[i for i,r in enumerate(rows,1) if r.startswith('NSC_DETE ')]
        sources=[i for i,r in enumerate(rows,1) if r.startswith('NSC_SRCR ')]
        pp=tmp/(k+'.ZMX');pp.write_bytes(raw)
        assert s.LoadFile(str(pp),False)
        report['cases'][k]=entry=dict(file=str(src.relative_to(folder)),sha=sha(src),settings=settings,det=det,sources=sources)
        entry['full']=trace(s,tmp,k,settings,1,0,det)
        for j in sources:
            s.NCE.GetObjectAt(j).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue=32
        entry['control']=trace(s,tmp,k,settings,1,32,det)
        dump('rect',report)
if __name__=='__main__':run(rect)

"""Full native controls for additional sources drawing wavelengths from the active system table."""
from native import *
def probe(s,text,tmp,ref):
    folder=assets.parent
    report=dict(version=ref['zosVersion'],cases={})
    for k,pattern in [('orders','Diffraction grating multiple orders.*'),('mems','MEMS device.*'),('diode','Diode sample.*'),('ronchi','Ronchi test.*'),('twyman','Twyman-Green.*')]:
        src=next(folder.rglob(pattern));raw=src.read_bytes()
        text=decode(raw)
        settings=list(map(float,re.search(r'NSCD [^\r\n]+',text)[0].split()[1:]))
        rows=re.split(r'\bNSOH ',text)[1:]
        det=[i for i,r in enumerate(rows,1) if r.startswith('NSC_DETE ')]
        pp=tmp/(k+'.ZMX');pp.write_bytes(raw)
        report['cases'][k]=entry=dict(file=str(src.relative_to(folder)),sha=sha(src),settings=settings,det=det)
        try:
            assert s.LoadFile(str(pp),False)
            entry['full']=trace(s,tmp,k,settings,1,0,det)
        except Exception as exc:entry['error']=str(exc)
        dump('active',report)
if __name__=='__main__':run(probe)

"""Native control of Color Fringes polarization modes, preserving the test's exact substitutions."""
import native
from native import *
def probe(s,text,tmp,ref):
    src=next(assets.glob('Color Fringes.ZMX'));text=decode(src.read_bytes())
    settings=list(map(float,re.search(r'NSCD [^\r\n]+',text)[0].split()[1:]))
    report=dict(version=ref['zosVersion'],sha=sha(src),cases={})
    root=here/'modes';root.mkdir(exist_ok=True);native.here=root
    for mode in [3,0,1,2]:
        k=f'mode{mode}'
        pp=tmp/(k+'.ZMX')
        if mode==3:pp.write_bytes(src.read_bytes())
        else:pp.write_text(text.replace('NSBR 0 3 1',f'NSBR 0 {mode} 1'),encoding='utf-16',newline='')
        assert s.LoadFile(str(pp),False)
        o=s.NCE.GetObjectAt(2);saved=tmp/(k+'-out.ZMX')
        s.SaveAs(str(saved))
        entry=report['cases'][k]=dict(loaded=re.findall(r'NSBR 0 \d+ \d+',decode(saved.read_bytes())),properties={})
        for prop in dir(o):
            if "biref" in prop.lower():
                try:entry['properties'][prop]=properties(getattr(o,prop))
                except:pass
        entry['sample']=trace(s,tmp,k,settings,1,16,[4])
        dump('modes',report)
if __name__=='__main__':run(probe)

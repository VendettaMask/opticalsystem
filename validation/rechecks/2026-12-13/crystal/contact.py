"""Fixed orthogonal controls for uniaxial contacts, in modified copies only."""
from native import *
def controls(s,text,tmp,ref):
    raw=decode(next(assets.glob('Wollaston*')).read_bytes())
    settings=list(map(float,re.search(r'NSCD [^\r\n]+',raw)[0].split()[1:]))
    for name,tilt,right,material in [('joint0',0,None,'KDP'),('joint10',10,None,'KDP'),('jointCoated',5,'I.95','KDP'),('jointCross',5,None,'CALCITE')]:
        copy,n=re.subn(r'NSCS 6 1 \S+ \S+ ','NSCS 6 0 1 1 ',raw,count=1)
        assert n==1
        a,b=copy.rsplit('NSOH NSC_POBJ',1)
        if right:b=b.replace('NSCS 1 1 _NONE_',f'NSCS 1 1 {right}',1)
        b=b.replace(' KDP',f' {material}',1)
        copy=(a+'NSOH NSC_POBJ'+b).replace('3.500000000000E+01 5.000000000000E+00 ',f'3.500000000000E+01 {tilt} ',1)
        pp=tmp/(name+'.ZMX')
        pp.write_bytes(copy.encode('utf-16'))
        assert s.LoadFile(str(pp),False)
        trace(s,tmp,name,settings,1,1,[4])
if __name__=='__main__':run(controls)

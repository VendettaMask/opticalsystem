"""Native isolated screens at the plate entrance and downstream, without changing the source budget."""
from native import *
def probe(s,text,tmp,ref):
    src=next(assets.glob('Imaging through*'))
    raw=decode(src.read_bytes())
    settings=list(map(float,re.search(r'NSCD [^\r\n]+',raw)[0].split()[1:]))
    text,n=re.subn(r'NSCS 6 1 \S+ \S+ ',f'NSCS 6 0 1 0 ',raw,count=1)
    assert n==1
    cases={}
    for prefix,z,size in [('input',-.1,6),('slide',.0005,6),('exit',31,9)]:
        a,b=text.rsplit('NSOH NSC_DETE',1)
        b=b.replace('2.100000000000E+02 ',str(z)+' ',1)
        b=b.replace('1.000000000000E+01 ',str(size)+' ',2)
        pp=tmp/(prefix+'.ZMX')
        pp.write_bytes((a+'NSOH NSC_DETE'+b).encode('utf-16'))
        assert s.LoadFile(str(pp),False)
        cases[prefix]=trace(s,tmp,prefix,settings,1,0,[5])
        dump('slide',cases)
if __name__=='__main__':run(probe)

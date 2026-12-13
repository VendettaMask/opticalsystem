"""Separate fixed Jones controls. No original references are replaced."""
from native import *
def controls(s,text,tmp,ref):
    for key,pattern in [('prism','Wollaston*'),('disp','Extraordinary*')]:
        src=next(assets.glob(pattern))
        raw=decode(src.read_bytes())
        settings=list(map(float,re.search(r'NSCD [^\r\n]+',raw)[0].split()[1:]))
        for name,x,y in [('X',1,0),('Y',0,1),('D',1,1)]:
            name=key+name
            copy,n=re.subn(r'NSCS 6 1 \S+ \S+ ',f'NSCS 6 0 {x} {y} ',raw,count=1)
            assert n==1
            pp=tmp/(name+'.ZMX')
            pp.write_bytes(copy.encode('utf-16'))
            assert s.LoadFile(str(pp),False)
            trace(s,tmp,name,settings,1,4 if key=='disp' else 1,[4] if key=='prism' else [3,4])
if __name__=='__main__':run(controls)

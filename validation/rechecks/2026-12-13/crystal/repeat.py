"""Independent full source runs. Preserve every original run and the additional fixed Jones controls separately."""
from native import *
def repeat(s,text,tmp,ref):
    report=dict(version=ref['zosVersion'],cases={})
    for k,filename,det in [('disp','Extraordinary*',[3,4]),('cube','Imaging*',[5])]:
        src=next(assets.glob(filename))
        raw=src.read_bytes()
        text=decode(raw)
        settings=list(map(float,re.search(r'NSCD [^\r\n]+',text)[0].split()[1:]))
        for control in [False,True]:
            data=raw
            if control:
                # For a diagonal projected axis use X to distribute the two modes equally.
                new,n=re.subn(r'NSCS 6 1 \S+ \S+ ',f'NSCS 6 0 1 {int(k=="disp")} ',text,count=1)
                assert n==1
                data=new.encode('utf-16')
            key=k+('-fixed' if control else '-repeat')
            pp=tmp/(key+'.ZMX')
            pp.write_bytes(data)
            assert s.LoadFile(str(pp),False)
            report['cases'][key]=entry=dict(original=sha(src),runFile=sha(pp),runs=[])
            for i in range(2 if control else 5):
                result=trace(s,tmp,key+str(i),settings,1,0,det)
                entry['runs'].append(result)
                assert result['success'] and not result['errors']
                dump('repeat',report)
if __name__=='__main__':run(repeat)

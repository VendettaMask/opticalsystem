"""Orthogonal tests for address order and hinge orientation. Original detector files are never modified."""
import native
from native import *
def probe(s,text,tmp,ref):
    folder=assets.parent
    src=next(folder.rglob('MEMS device.zmx'))
    raw=src.read_bytes()
    text=decode(raw)
    settings=list(map(float,re.search(r'NSCD [^\r\n]+',text)[0].split()[1:]))
    report=dict(version=ref['zosVersion'],sha=sha(src),cases={})
    a,b=text.split("NSOH NSC_DMDT ",1)
    root=here/'mems';root.mkdir(exist_ok=True);native.here=root
    for k,params in [('original',None),('row',[4,3,24,24,-7,3,11,0,0, 2+0*3+1*9]),
                     ('column',[4,3,24,24,-7,3,11,0,1, 2+0*3+1*9+2*27]),
                     ('pixel',[4,3,24,24,-7,3,11,0,2, sum(3**i*v for i,v in enumerate([2,0,1,2,0,2,1,0,1,0,0,2]))]),
                     ('flat0',[1,1,24,24,9,13,-5,0,2,0]),
                     ('flat90',[1,1,24,24,9,13,-5,90,2,0]),
                     ('flat35',[1,1,24,24,9,13,-5,35,2,0]),
                     ('flatm15',[1,1,24,24,9,13,-5,-15,2,0])]:
        pp=tmp/(k+'.ZMX')
        if params is None:pp.write_bytes(raw)
        else:
            dest=b
            for i,p in enumerate(params,1):
                dest,n=re.subn(r'(NSOD '+str(i)+r' )\S+',lambda m:m[1]+format(p,'.12E'),dest,count=1)
                if n!=1:raise ValueError(i)
            pp.write_text(a+"NSOH NSC_DMDT "+dest,encoding='utf-16',newline='')
        assert s.LoadFile(str(pp),False)
        o=s.NCE.GetObjectAt(2)
        def read_index(i):
            cell=o.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
            return cell.IntegerValue if 'int' in str(cell.DataType).lower() else cell.DoubleValue
        entry=report['cases'][k]=dict(parameters=params,loaded=[read_index(i) for i in range(1,11)])
        entry['sample']=trace(s,tmp,k,settings,1,128 if params is None or params[0]>1 else 8,[6,7,8])
        dump('report',report)
if __name__=='__main__':run(probe)

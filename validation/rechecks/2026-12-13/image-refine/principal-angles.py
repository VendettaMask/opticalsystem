from pathlib import Path
import numpy as np
import json,hashlib
from PIL import Image
here=Path(__file__).resolve().parent
def analytic(row):
    n=2*row['sampling'];f=row['f'];field=np.deg2rad(row['field'])
    pitch=2*np.tan(.5*field/480)/np.sqrt(1+2*np.tan(.5*field/480)**2)
    t=np.linspace(-1,1,n)
    x,y=np.meshgrid(t,t)
    keep=x*x+y*y<=1
    pu,pv=.5*x[keep]/f,.5*y[keep]/f
    fields=np.array([(b*640/480*field/2,-a*field/2) for a in [-1,0,1] for b in [-1,0,1]])
    outputs={}
    for mode in ('cos','slope','angle'):
        def ab(ux,uy):
            if mode=='cos':
                q=np.sqrt(1+ux*ux+uy*uy)
                return ux/q,uy/q
            if mode=='slope':return ux,uy
            return np.arctan(ux),np.arctan(uy)
        ks=[]
        for ax,ay in fields:
            sx,sy=np.tan(ax),np.tan(ay)
            a,b=ab(sx,sy);r,s=ab(sx-pu,sy-pv)
            ix=16+np.rint((r-a)/pitch).astype(int)
            iy=15-np.rint((s-b)/pitch).astype(int)
            assert (ix>=0).all() and (ix<32).all() and (iy>=0).all() and (iy<32).all()
            hits=np.bincount(iy*32+ix,minlength=1024).reshape(32,32)
            ks.append(np.floor(255*hits/hits.max()).astype(int))
        outputs[mode]=np.stack(ks)
    return outputs
def read_rows(group):
    for row in json.loads((here/(group+'.json')).read_bytes()):
        data=here/'bin'/group/(row['file']+'.png')
        if not data.exists():data=here/'controls'/group/(row['file']+'.png')
        im=np.asarray(Image.open(data).convert('RGB'))
        assert hashlib.sha256(im.tobytes()).hexdigest()==row['sha']
        assert np.all(im==im[:,:,0,None])
        k=np.asarray([im[r:r+32,t:t+32,0] for r in (65,225,385) for t in (90,303,516)]).astype(int)
        yield row,k
summary=[]
for group in ['native-optic','held-optic']:
 for row,k in read_rows(group):
    entry={**row,'batch':group}
    for mode,theta in analytic(row).items():
        d=abs(theta-k)
        entry[mode]=dict(count=int(d.size),peak=int(d.max()),different=int(np.count_nonzero(d)),l1=int(d.sum()))
    summary.append(entry)
    print(row['f'],row['field'],row['sampling'],*(entry[m]['l1'] for m in ['cos','slope','angle']),entry['angle']['peak'])
(here/'principal-angles.json').write_text(json.dumps(summary,indent=2)+'\n')

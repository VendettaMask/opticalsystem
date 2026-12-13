"""Independent shrink controls, including rejected nearest-address hypotheses."""
from pathlib import Path
from PIL import Image
import hashlib,csv,json
import numpy as np
here=Path(__file__).resolve().parent
rows=[]
for group in ['compact','held-compact']:
    for case in json.loads((here/(group+'.json')).read_bytes()):
        w,h=case['w'],case['h'];q=case['scale']
        path=here/'bin'/group/(case['file']+'.png')
        if not path.exists():path=here/'controls'/group/(case['file']+'.png')
        im=np.asarray(Image.open(path).convert('RGB'))
        assert hashlib.sha256(im.tobytes()).hexdigest()==case['sha']
        data=im.astype('int16')
        r,c=np.indices((h,w))
        x=c+(q-1)*(c-(w-1)/2)
        y=r+(q-1)*(r-(h-1)/2)
        dx=((data[:,:,0]-1)//4-np.rint(x).astype(int)+32)%64-32
        dy=((data[:,:,1]-1)//4-np.rint(y).astype(int)+32)%64-32
        valid=data[:,:,2]>0
        rows.append(dict(group=group,case=case['file'],mode=case['kind'],w=w,h=h,psf=case['psf'],
            q=q,x_shift=round((1-q)*(w-1)/2,6),y_shift=round((1-q)*(h-1)/2,6),
            pixels=w*h,unlit=int(np.sum(~valid)),
            dx=int(np.count_nonzero(dx[valid])),dy=int(np.count_nonzero(dy[valid])),
            last_dx=int(np.count_nonzero(dx[valid&(c==w-1)])),last_dy=int(np.count_nonzero(dy[valid&(c==w-1)]))))
with (here/'compact-check.csv').open('w',newline='') as f:
    w=csv.DictWriter(f,list(rows[0]))
    w.writeheader();w.writerows(rows)
print(len(rows),'verified')
for record in rows:
    if record['mode']=='geo' and record['w']==840 and record['x_shift']==4.27:print(record)

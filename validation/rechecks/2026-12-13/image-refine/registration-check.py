"""Diagnostics only. No reference pixels participate in trial rendering."""
import json
from pathlib import Path
import numpy as np
from PIL import Image
import sys
here=Path(__file__).resolve().parent
sys.path.insert(0,str(here.parent/'seq/registration'))
from projection import footprint,sample
archive=here.parents[1]/'2026-11-29/full-resolution-image/native'
w,h=640,480
n=w*h
r,c=np.indices((h,w))
inside=(r>=16)&(r<h-16)&(c>=16)&(c<w-16)
records={}
def metric(test,ref):
    data=np.stack(test,axis=2)
    diff=abs(np.rint(data/data.max()*255)-ref)
    return {k:dict(count=int(diff[m].size),mae=float(diff[m].mean()),peak=int(diff[m].max()),sum=int(diff[m].sum()))
        for k,m in (('all',c>=0),('inside',inside),('border',~inside),('right',c>=w-16))}
for name in ('Binocular_System','Beam Expander'):
    ref=np.asarray(Image.open(archive/name/'photo-on.png').convert('RGB'))
    variants={'retained':[],'quadratic':[],'nearest':[]}
    records[name]={}
    worst=[]
    for ch in range(3):
        data=np.fromfile(here/'bin/final'/f'{name}-{ch}.bin','<f8')
        x,y=data[:2*n].reshape(h,w,2).transpose(2,0,1)
        z=data[2*n:-9-n].reshape(h+2,w+2)
        image=data[-n:].reshape(h,w)
        mirror=np.max(abs(x-x[::-1]))<1e-10 and np.max(abs(y+y[::-1]-h+1))<1e-10
        spans=x.min()<0 or x.max()>w-1 or y.min()<0 or y.max()>h-1
        u=(c+1)/(2*w-1) if spans else 0.
        v=np.where(mirror&(r<h/2),r+1,r-h)/(2*h-1) if spans else 0.
        def cell(X):
            B,A=np.gradient(X)
            aa=np.gradient(A,axis=1);ab=np.gradient(B,axis=1);bb=np.gradient(B,axis=0)
            reg=X+u*A+v*B
            quad=reg+.5*(aa*u*u+2*ab*u*v+bb*v*v)
            horizontal=X is x
            return reg,A-horizontal,B-(not horizontal),*(footprint(k,A-horizontal,B-(not horizontal))+1 for k in (reg,quad))
        rx,xx,xy,x0,x2=cell(x)
        ry,yx,yy,y0,y2=cell(y)
        base=sample(z,x0,y0)
        # Only the full, unconstrained projection branch. Leave boundaries
        # and all reflected seam cases unmodified for both alternatives.
        q=data[-9-n:-n].reshape(3,3)
        concentration=sample(q,(x+.5)*2/w,(y+.5)*2/h)
        radius=np.minimum(16,.5/concentration)
        target=(concentration<=.5)&(np.minimum(x,w-1-x)>=1+radius)&(np.minimum(y,h-1-y)>=1+radius)
        if not spans:target=np.ones_like(x,dtype=bool)
        if mirror and spans:target &= (abs(2*y-h+1)>=32)
        if mirror and spans:target &= ~((w-1-c>=13)&(w-1-c<=16)&(x-c>=5)&(x-c<6))
        assert np.max(abs((image-base)[target]),initial=0)<1e-10
        variants['retained'].append(image)
        variants['quadratic'].append(np.where(target,sample(z,x2,y2),image))
        variants['nearest'].append(np.where(target,sample(z,np.rint(rx)+1,np.rint(ry)+1),image))
        app=np.asarray(Image.open(here/'final'/(name+'.png')).convert('RGB')).astype(int)
        diff=abs(app[:,:,ch]-ref[:,:,ch])
        for region,mask in (('inside',inside),('right',c>=w-16)):
            row,col=np.unravel_index((diff*mask).argmax(),diff.shape)
            point=(row,col)
            item=dict(region=region,ch='RGB'[ch],x=int(col),y=int(row),observed=int(app[row,col,ch]),reference=int(ref[row,col,ch]),
               diff=int(diff[point]),physical=[float(q[point]) for q in (x,y)],
               registered=[float(q[point]) for q in (rx,ry)],residual=[float(q[point]) for q in (xx,xy,yx,yy)])
            if col==w-2 and rx[point]>w-.5 and rx[point]-col>1.5:
                inward=(row,slice(col-4,col-2))
                item['phase']=float(np.mean((rx-c)[inward])-1.5)
                item['normal']=float(np.mean(xx[inward]))
                item['shear']=float(np.mean(xy[inward]))
            worst.append(item)
    records[name]['worstByChannel']=worst
    records[name]['variants']={key:metric(data,ref) for key,data in variants.items()}
    for key,value in records[name]['variants'].items(): print(name,key,value['inside'])
(here/'registration-check.json').write_text(json.dumps(records,indent=2)+'\n')

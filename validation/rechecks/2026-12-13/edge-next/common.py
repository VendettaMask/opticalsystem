from pathlib import Path
import numpy as np
import json,sys
from PIL import Image
root=Path(__file__).resolve().parent
session=root.parent
data=session/'seq/Probe/bin/latest'
registration=session/'seq/registration'
sys.path.insert(0,str(registration))
from projection import footprint,sample
from reconstruct import current
archive=session.parent/'2026-11-29/full-resolution-image/native'
names=['Binocular_System','Beam Expander']
h,w=480,640
n=h*w
row,col=np.indices((h,w))
inside=(row>=16)&(row<h-16)&(col>=16)&(col<w-16)
right=col>=w-16
regions=dict(full=col>=0,inside=inside,border=~inside,right=right)
def rgb(path):
    with Image.open(path) as image:
        assert image.size==(w,h)
        return np.asarray(image.convert('RGB'),dtype='int16')
def system(name):
    native=rgb(archive/name/'photo-on.png')
    release=rgb(root/'previous'/(name+'.png'))
    planes=[]
    for c in range(3):
        v=np.fromfile(data/f'{name}-{c}.bin','<f8')
        x,y=v[:2*n].reshape(h,w,2).transpose(2,0,1)
        z=v[2*n:-n-9].reshape(h+2,w+2)
        q=v[-n-9:-n].reshape(3,3)
        planes.append((x,y,z,q))
    return native,release,planes
def display(images):
    v=np.stack(images,axis=2)
    return np.rint(v*255/v.max()).astype('int16')
def metric(rgb,native):
    diff=abs(rgb-native)
    return {k:(float(diff[m].mean()),int(diff[m].max()),diff[m].sum(axis=0).tolist()) for k,m in regions.items()}


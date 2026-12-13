"""Invert the controlled ZRD launch coordinates; test the mapping on the full straight-through detector."""
import numpy as np,json
from pathlib import Path
here=Path(__file__).resolve().parent
r=json.loads((here/'none-rays.json').read_text());x,y=np.array([[a['segments'][0][k]/5 for k in 'xy']for a in r]).T
u=.5+(np.arcsin(x)+x*np.sqrt(1-x*x))/np.pi;v=.5+.5*y/np.sqrt(1-x*x)
print('u',u[:20]);print('v',v[:20]);print('res',max(abs(u*128-(u*128).round())),max(abs(v*128-(v*128).round())))
for a in (u,v):
 b=(a*128).round().astype('int')
 print('basis',[int(b[2**k-1]^(b[2**k-2] if k else 0)) for k in range(7)])

n=1000000
def sobol(seed):
    a=np.arange(1,n+1,dtype=np.uint32);a^=a>>1
    b=np.zeros_like(a)
    dirs=[i<<(31-j) for j,i in enumerate(seed)]
    for j in range(20):
        d=len(seed)
        if j>=d:dirs.append(dirs[j-d]^(dirs[j-d]>>d)^(dirs[j-1] if d==2 else 0))
        b ^= ((a>>j)&1)*dirs[j]
    return b/4294967296.
u2=sobol([1]);v2=sobol([1,1])
print(max(abs(u2[:64]-u)),max(abs(v2[:64]-v)))
x2=2*u2-1
for _ in range(12):
    c=np.sqrt(1-x2*x2)
    x2 += (np.pi*(u2-.5) - np.arcsin(x2)-x2*c)/(2*c)
y2=(2*v2-1)*np.sqrt(1-x2*x2)
print('max native launch diff',max(abs(x2[:64]-x)),max(abs(y2[:64]-y)))
a=np.array(json.loads((here/'original-5.json').read_text())).reshape(100,100)
b=np.array(json.loads((here/'core-before-sobol.json').read_text())['Detectors'][0]['PowerByWavelength']['1']).reshape(100,100)
def detect(x,y):
    x=x*5;y=y*5
    hit=(abs(x)<=4)&(abs(y)<=4)&~((abs(x)<=2)&(abs(y)<=2))&~((abs(y)<=1)&(x>2))
    xx=x[~hit]*10+49.5;yy=y[~hit]*10+49.5
    out=np.zeros((100,100))
    for dx in (0,1):
        for dy in (0,1):
            ix=np.floor(xx).astype(int)+dx
            iy=np.floor(yy).astype(int)+dy
            w=(1-abs(xx-ix))*(1-abs(yy-iy))
            np.add.at(out,(np.clip(iy,0,99),np.clip(ix,0,99)),w/n)
    return out
c=detect(x2,y2)
for p in (c,a,b):
    print('sum',p.sum(),'mae',abs(p-a).mean(),'max',abs(p-a).max(),'mismatches',np.sum(abs(p-a)>1e-10),'min',np.min(a-p))
print('native',a[50,50],a[49,50],a[50,49],a[49,49])
print('predicted',c[50,50],c[49,50],c[50,49],c[49,49])

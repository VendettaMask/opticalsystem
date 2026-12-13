"""Independent sphere and torus checks using only emitted ZRD rays and recorded scene dimensions."""
from pathlib import Path
from math import dist
import json,struct
import mpmath as mp
mp.mp.dps = 80
root=Path(__file__).resolve().parent
def zrd(name):
 data=(root.parent/'led-total'/(name+'.zrd')).read_bytes()
 assert struct.unpack_from('<i',data)[0]==2005
 i=8;arr=[]
 while i<len(data):
  count=struct.unpack_from('<i',data,i)[0];i+=4
  arr.append([struct.unpack_from('<10i25d',data,i+240*j) for j in range(count)]);i+=240*count
 assert i==len(data)
 return arr
def path(r,i):
 p=[]
 while i>0:p.append(r[i]);i=r[i][6]
 return p[::-1]
def xyz(v):return tuple(v[t] for t in 'XYZ')
def tree(j,directory=root):
 import gzip
 data=directory/f'tree{j}.json'
 if data.exists():return json.loads(data.read_text())
 return json.loads(gzip.decompress(data.with_suffix('.json.gz').read_bytes()))
def sphere():
 r=zrd("sample")[370]
 p=[mp.mpf(t)-c for t,c in zip(r[4][12:15],[0,0,2.5])]
 k=list(map(mp.mpf,r[6][15:18]))
 aa=sum(x*x for x in k);bb=2*sum(x*y for x,y in zip(p,k));cc=sum(x*x for x in p)-1
 candidates=[]
 for t in mp.polyroots([aa,bb,cc]):
  x,y,z=[x+t*y for x,y in zip(p,k)]
  candidates.append(dict(distance=float(t),radius=float(mp.hypot(x,y)),z=float(z+2.5),vertexSheet=bool(z<=0),
                         inClear=bool(mp.hypot(x,y)<=mp.mpf('.3')),nativeError=dist([float(x),float(y),float(z+2.5)],r[6][12:15])))
 q=dict(root=370,analytic=candidates,native=dict(obj=r[6][2],face=r[6][3],xyz=r[6][12:15]))
 for name,directory in [('before',root/'before'),('after',root)]:
  branches=tree(370,directory)
  seg=next(b['seg'][3] for b in branches if len(b['seg'])>3 and b['seg'][3]['obj']==2)
  q[name]=dict(branches=len(branches),obj=seg['obj'],face=seg['face'],point=xyz(seg['p']),error=dist(xyz(seg['p']),r[6][12:15]))
 return q

def torus_roots(launch,direction,side):
 # In world space the bend has an X axis, centre (0, +/-0.5, 1.41), and a 90-degree segment.
 # Solve [|p+t*d|^2+R^2-r^2]^2 - 4 R^2 ((y+t*dy)^2+(z+t*dz)^2) = 0.
 x,y,z=map(mp.mpf,launch);u,v,w=map(mp.mpf,direction)
 y=side*y-mp.mpf('.5');z-=mp.mpf('1.41');v*=side
 R=mp.mpf('.2');r=mp.mpf('.05')
 a=u*u+v*v+w*w;b=2*(u*x+v*y+w*z);c=x*x+y*y+z*z+R*R-r*r
 eq=[a*a,2*a*b,b*b+2*a*c-4*R*R*(v*v+w*w),2*b*c-8*R*R*(y*v+z*w),c*c-4*R*R*(y*y+z*z)]
 vals=[]
 for t in mp.polyroots(eq,maxsteps=300,extraprec=200):
  if mp.im(t)!=0 or t<=0:continue
  X,Y,Z=x+t*u,y+t*v,z+t*w
  assert abs(mp.hypot(X,mp.hypot(Y,Z)-R)-r)<mp.mpf('1e-60')
  vals.append(dict(distance=float(t),angleDegrees=float(mp.degrees(mp.atan2(Z,Y))),insideQuarter=bool(Y>=0 and Z>=0)))
 return vals

def bends():
 zr=zrd("sample2")
 for j in [2853,4492,7108,7727]:
  r=zr[j];ll=tree(j)
  loc=[b['seg'] for b in ll if b['status']=='DetectorHit' and not any(a['type'].startswith('Diffuse') for a in b['seg'])]
  nat=[path(r,i) for i,q in enumerate(r) if q[2]==4 and not any(t[0]&128 for t in path(r,i))]
  for n in nat:
   if any([t[2] for t in n]==[u['obj'] for u in b] for b in loc):continue
   def same_len(b):
    for u,(t,a) in enumerate(zip(n,b)):
     if t[2]!=a['obj'] or dist(t[12:15],xyz(a['p']))>1e-5:return u
    return min(len(n),len(b))
   def score(b):
    k=same_len(b)
    return (k,-dist(n[k][15:18],xyz(b[k-1]['k'])) if 0<k<len(n) else -10)
   b=max([branch["seg"] for branch in ll],key=score)
   i=same_len(b)
   start=n[i-1][12:15];k=n[i][15:18]
   q=dict(root=j,step=i+1,start=start,direction=k,priorPositionError=dist(start,xyz(b[i-1]['p'])),incidentDirectionError=dist(k,xyz(b[i-1]['k'])),
          nativeObject=n[i][2],nativeDistance=dist(start,n[i][12:15]),localObject=b[i]['obj'],localDistance=dist(start,xyz(b[i]['p'])),
          torusCandidates=torus_roots(start,k,1 if (n[i][2]==6 or b[i]['obj']==6) else -1))
   if q['localObject']==10:
    # Contact wire tapers from .05 to .02 over .3 toward +Y, axis x=0, z=1.61.
    x,y,z=xyz(b[i]['p']);q['contactWireResidual']=abs((x*x+(z-1.61)**2)**.5-(.05-.1*(y+.5)))
   yield q
   break
if __name__=='__main__':
 result=dict(sphere=sphere(),bends=list(bends()))
 (root/'geometry.json').write_text(json.dumps(result,indent=2)+'\n')
 print(result['sphere'])
 for case in result['bends']:print(case['root'],case['nativeDistance'],case['localDistance'],case['torusCandidates'])

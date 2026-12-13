from pathlib import Path
import math,json,cmath,hashlib
from math import sqrt,acos,degrees,atan2,pi
here=Path(__file__).resolve().parent
catalog=Path.home()/'Documents/Zemax/ScatterData/BrownVinyl.bsdf'
lines=catalog.read_text().splitlines()
az=list(map(float,lines[11].split()));rad=list(map(float,lines[13].split()))
table=[list(map(float,line.split())) for line in lines[78:97]]
assert len(table)==19 and table[0][4]==.05476
def nearest(x,s):return min(s,key=lambda y:abs(x-y))
rows=[]
for name in ['sweep','specular','boundary','narrow']:
 if not (here/(name+'.json')).exists():continue
 capture=json.loads((here/(name+'.json')).read_text())
 assert hashlib.sha256(catalog.read_bytes()).hexdigest()==capture['catalogSha256']
 for j,rec in enumerate(capture['records']):
    seg=rec['segments'];hit=seg[1]
    z=complex(.7,7);c=sqrt(.75);q=cmath.sqrt(z*z-.25)
    rs=abs((c-q)/(c+q))**2;rp=abs((z*z*c-q)/(z*z*c+q))**2
    es=hit['exr']**2+hit['exi']**2
    R=es*rs+(1-es)*rp
    for k,g in enumerate(seg[2:]):
        x,y,w=[g[d] for d in 'lmn']
        ds=[[val-hit[axis] for axis,val in zip('xyz',pos)] for pos in rec['positions']]
        def dist(v):
            l=sum(o*i for o,i in zip([x,y,w],v))
            return sum((a-b*l)**2 for a,b in zip(v,[x,y,w]))
        tid=k//2 if len(seg)==8 else min(range(3),key=lambda i:dist(ds[i]))
        d2=sum(a*a for a in ds[tid])
        F=g['intensity']*2/(R*y*pi*.25/(d2+.25))
        theta=degrees(acos(c*y+.5*w))
        phi=degrees(atan2(abs(x),.5*y-c*w))
        a=nearest(phi,az);b=nearest(theta,rad)
        expected=table[az.index(a)][rad.index(b)]
        closest=min((abs(v-F),az[ai],rad[bi],v) for ai,row in enumerate(table) for bi,v in enumerate(row))
        delta=F-expected
        projection=pi*.25/(d2+.25)
        cone=2*pi*(1-sqrt(d2/(d2+.25)))
        alpha=math.asin(sqrt(dist(ds[tid])/d2))
        row=dict(run=name,case=j,child=k,target=tid+3,hit=g['hitObj'],d=sqrt(d2),rho=sqrt(dist(ds[tid])),R=R,F=F,theta=theta,phi=phi,nearestRadial=b,nearestAzimuth=a,table=expected,delta=delta,matchedCell=closest[1:],
                projectedCap=projection,solidAngle=cone,measuredCap=g['intensity']*2/(R*y*expected) if expected else None,
                rayAngle=degrees(alpha),halfAngle=degrees(math.atan2(.5,sqrt(d2))),
                diskRadiusFraction=math.tan(alpha)*sqrt(d2)/.5)
        rows.append(row)
        if name=='narrow':print(name[0],j,k,'%.6f %.5f'%(theta,phi),round(F,7),expected,'ok' if abs(delta)<1e-10 else closest)
print(len(rows),sum(abs(r['delta'])<1e-10 for r in rows))
print('max relative BRDF discrepancy',max(abs(r['delta']/r['F']) for r in rows))
print('max angular disk fraction',max(r['diskRadiusFraction'] for r in rows))
print('max radial angle',max(r['theta'] for r in rows))
print('near-field relative cap errors',max(abs(r['measuredCap']/r['projectedCap']-1) for r in rows if r['d']<9),
      max(abs(r['measuredCap']/r['solidAngle']-1) for r in rows if r['d']<9))
(here/'recovered.json').write_text(json.dumps(rows,indent=2))

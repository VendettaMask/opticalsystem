"""Independent azimuth quadrature with exact radial integration including the finite detector aperture."""
from pathlib import Path
import numpy as np
import json,math,cmath,hashlib
here=Path(__file__).resolve().parent
catalog=Path.home()/'Documents/Zemax/ScatterData/BrownVinyl.bsdf'
lines=catalog.read_text().splitlines()
capture=json.loads((here.parent/'native.json').read_text())
assert hashlib.sha256(catalog.read_bytes()).hexdigest()==capture['catalogSha256']
az=np.radians(list(map(float,lines[11].split())))
rad=np.radians(list(map(float,lines[13].split())))
table=np.array([list(map(float,line.split())) for line in lines[78:97]])
declared=float(lines[77].split()[1])
assert table[0,4]==.05476
# Direction = cos(t)*(0,c,1/2)+sin(t)*(sin(p),cos(p)/2,-c*cos(p)).
# m is Y, the surface-normal direction cosine. Integral is F m sin(t) dt dp.
c=math.sqrt(.75)
def integral(limit,linear,detector,n):
    limit=math.radians(limit)
    bounds=lambda axis,top:np.r_[0,(axis[1:]+axis[:-1])/2,top]
    ab=az if linear else bounds(az,np.pi)
    rb=np.r_[rad,limit] if linear else bounds(rad,limit)
    total=0.
    for a,(p0,p1) in enumerate(zip(ab[:-1],ab[1:])):
        phi=p0+(np.arange(n)+.5)*(p1-p0)/n
        cp=np.cos(phi)
        top=np.minimum(limit,np.arctan2(c,-.5*cp))
        if detector:
            # z/m is always above the negative edge tan(30-80.5) > -2.77.
            top=np.minimum(top,np.arctan2(5*c,np.sin(phi)-2.5*cp))
            zmax=15-(2+10/math.sqrt(3))
            top=np.minimum(top,np.arctan2(zmax*c-.5,-(c+.5*zmax)*cp))
        def J(x):return c*np.sin(x)**2/2+cp*(x/4-np.sin(2*x)/8)
        def J1(x):return c*(-x*np.cos(2*x)/4+np.sin(2*x)/8)+cp*(x*x/8-x*np.sin(2*x)/8-np.cos(2*x)/16)
        def f(idx):
            start=table[a,idx]
            return start+(table[a+1,idx]-start)*(phi-p0)/(p1-p0) if linear else start
        for r,(t0,t1) in enumerate(zip(rb[:-1],rb[1:])):
            if t0==t1:continue
            t=np.clip(top,t0,t1)
            w=J(t)-J(t0)
            part=f(r)*w
            if linear and r+1<len(rad):
                part+=(f(r+1)-f(r))/(t1-t0)*(J1(t)-J1(t0)-t0*w)
            total+=np.sum(part)*(p1-p0)/n
    return float(total*2)
z=complex(.7,7);q=cmath.sqrt(z*z-.25)
rs=abs((c-q)/(c+q))**2;rp=abs((z*z*c-q)/(z*z*c+q))**2
reflectance=(rs+rp)/2
s=capture['records'][1]['segments']
es=s[1]['exr']**2+s[1]['exi']**2
single=sum(g['intensity'] for g in s[2:])/(es*rs+(1-es)*rp)
nativePower=capture['records'][0]['detectors'][0]['power']
out=dict(table=declared,singleRayTIS=single,unpolarizedR=reflectance,nativeMillionPower=nativePower,controls=[])
for n in [1024,4096]:
    for limit in [80,80.5]:
        for linear in [False,True]:
            allPower=integral(limit,linear,False,n)
            sensorPower=integral(limit,linear,True,n)
            row=dict(limit=limit,model='bilinear' if linear else 'nearest',azimuthSamplesPerCell=n,hemisphere=allPower,
                detector=sensorPower,detectorWatts=sensorPower*reflectance,usingRecordedTisWatts=sensorPower*reflectance*declared/allPower,
                directMinusNative=sensorPower*reflectance-nativePower,recordedTisMinusNative=sensorPower*reflectance*declared/allPower-nativePower)
            out['controls'].append(row)
print(declared,single,reflectance,nativePower)
for row in out['controls'][-4:]:print(row)
(here/'integrals.json').write_text(json.dumps(out,indent=2))

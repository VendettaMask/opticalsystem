"""Independent projected-area quadrature, native and product raw pixel comparison."""
from pathlib import Path
import cmath
from math import cos,sin,sqrt,log,pi,radians,fsum
import json
out=Path(__file__).resolve().parent
native=json.loads((out/'native.json').read_text())
def abg(angle):
    c=cos(radians(angle))
    table=[(1,.015),(cos(radians(45)),.00552),(cos(radians(70)),.001)]
    i=0 if c>=table[1][0] else 1
    t=min(1,max(0,(table[i][0]-c)/(table[i][0]-table[i+1][0])))
    def integral(b,theta=angle):
        h2=sin(radians(theta))**2
        q=1+b-h2
        return .01*pi*log((q+sqrt(q*q+4*b*h2))/(2*b))
    a,b=table[i][1],table[i+1][1]
    return ((1-t)*integral(a)+t*integral(b), (1-t)*integral(a,i*45)+t*integral(b,45 if i==0 else 70),
            integral((1-t)*a+t*b))
def mirror(angle):
    c=cos(radians(angle));m=complex(.7,7)
    q=cmath.sqrt(m*m-1+c*c)
    return (abs((c-q)/(c+q))**2,abs((m*m*c-q)/(m*m*c+q))**2)
if (out/'native-angles.json').exists():
    data=json.loads((out/'native-angles.json').read_text())
    rows=[]
    knots={p['angle']:p['tis'] for p in data['records']}
    for record in data['records']:
        a=record['angle'];raw=record['tis']
        physical,rowmix,abmix=abg(a)
        lo,hi=(0,45) if a<45 else (45,70)
        x=lambda d:sin(radians(d))
        t=min(1,max(0,(x(a)-x(lo))/(x(hi)-x(lo))))
        atKnots=(1-t)*knots[lo]+t*knots[hi]
        projected=(1-t)*abg(lo)[0]+t*abg(hi)[0]
        s=record['segments']
        actual=sum(g['intensity'] for g in s[2:])
        rows.append(dict(degrees=a,native=raw,projectedIntegral=projected,nativeMinusProjected=raw-projected,
                         nativeKnotInterpolation=atKnots,nativeMinusInterpolatedKnots=raw-atKnots,
                         normalCosineTrial=physical,nativeMinusTrial=raw-physical,normalCosineTis=rowmix,
                         normalCosineLinearB=abmix,reflectance=actual,Rs=mirror(a)[0],RsDifference=actual-mirror(a)[0]))
    print('Angle sweep absolute maxima', {k:max(abs(r[k]) for r in rows) for k in
          ('nativeMinusProjected','nativeMinusInterpolatedKnots','nativeMinusTrial','RsDifference')})
    (out/'angles.json').write_text(json.dumps(rows,indent=2))
if not (out/'workbench.json').exists():
    raise SystemExit
ours=json.loads((out/'workbench.json').read_text())
assert ours['count']==native['records'][0]['rays']==1000000
assert ours['SourceSha256'].lower()==native['sha256']
assert ours['AbgScattering']['OriginalCatalogSha256'].lower()==native['catalogSha256']
assert ours['EnergyBalance']==ours['ReopenedEnergy']
assert ours['TotalBranchCount']==7000000
# Composite Simpson integration in detector coordinates relative to the actual mirror strike.
# dP / (R Pin) = BSDF * cos(theta_mirror) * cos(theta_detector) * dArea / distance^2.
def power(z,half,m):
    h=sqrt(.5)
    step=half*2/m
    weights=[1 if i in (0,m) else 2 if i%2==0 else 4 for i in range(m+1)]
    def row(i):
        y=5-half+i*step
        def f(j):
            x=-half+j*step
            d=x*x+y*y+z*z
            return y*z*.01/(.00552+x*x/d+(z/sqrt(d)-h)**2)/(d*d)*weights[j]
        return fsum(f(j) for j in range(m+1))*weights[i]
    return fsum(row(i) for i in range(m+1))*step*step/9
reflectance=sum(mirror(45))/2
tis=abg(45)[0]
def expected(m):
    block=power(4.999,.01,m)
    background=power(5,5,m)-block
    return [reflectance*(1-tis+block),reflectance*background]
ideal=expected(1024)
s=native['records'][1]['segments']
nativeTis=sum(g['intensity'] for g in s[3:])/sum(g['intensity'] for g in s[2:])
summary=dict(referenceSha256=native['sha256'],catalogSha256=native['catalogSha256'],
             reflectance=reflectance,tis=tis,nativeTis=nativeTis,difference=nativeTis-tis,
             quadrature512=expected(512),quadrature1024=ideal,detectors=[])
for k,(a,b) in enumerate(zip(native['records'][0]['detectors'],ours['Detectors'])):
    width,height=b['PixelsX'],b['PixelsY']
    assert len(a['grid'])==height and all(len(row)==width for row in a['grid'])
    pixels=next(iter(b['PowerByWavelength'].values()))
    assert len(pixels)==width*height and len(b['PowerByWavelength'])==1
    delta=[abs(v-w) for v,w in zip(pixels,[v for row in a['grid'] for v in row])]
    j=delta.index(max(delta))
    total=b['TotalPowerWatts']; powerZ=a['power']
    summary['detectors'].append(dict(objectNumber=a['index'],width=width,height=height,native=powerZ,product=total,
        expectation=ideal[k],difference=total-powerZ,nativeMinusExpectation=powerZ-ideal[k],productMinusExpectation=total-ideal[k],
        maximumPixelAbs=max(delta),x=j%width,y=j//width,nativeAtPeak=a['grid'][j//width][j%width],productAtPeak=pixels[j],
        meanAbs=fsum(delta)/len(delta),rms=sqrt(fsum(p*p for p in delta)/len(delta))))
print(json.dumps(summary,indent=2))
(out/'comparison.json').write_text(json.dumps(summary,indent=2))

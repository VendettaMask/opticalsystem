"""Complementary controls only. Preserve raw native errors and 1e-12 W gates."""
import csv, hashlib, json
from pathlib import Path
import math,cmath

def dot(a,b): return sum(x*y for x,y in zip(a,b))

def independent(c):
    # Every test ray is meridional and crosses a bare PMMA-air boundary.
    # On the two folded paths its first interaction is with a metal mirror.
    theta=math.radians(c['angle']); phi=math.radians(c['phi'])
    kx,ky,kz=math.sin(theta)*math.cos(phi),math.sin(theta)*math.sin(phi),math.cos(theta)
    d=math.hypot(ky,kz)
    e=tuple(.6*x+.8*cmath.exp(1j*math.pi/4)*y for x,y in zip(
         (d,-kx*ky/d,-kx*kz/d),(0.,kz/d,-ky/d)))
    s=(-math.sin(phi),math.cos(phi),0.)
    u=abs(dot(e,s))**2; v=1-u
    for face in c['segments'][1:-1]:
        incident=tuple(face[k] for k in ('l','m','n'))
        normal=tuple(face[k+'Norm'] for k in 'xyz')
        assert abs(dot(s,incident))<1e-14 and abs(dot(s,normal))<1e-14
        ci=min(1,abs(dot(incident,normal)))
        reflected=face['status']=='Reflected'
        n1=face['index']; n2=.7+7j if reflected else 1.
        ct=cmath.sqrt(1-(n1/n2)**2*(1-ci*ci))
        rs=abs((n1*ci-n2*ct)/(n1*ci+n2*ct))**2
        rp=abs((n2*ci-n1*ct)/(n2*ci+n1*ct))**2
        u*=rs if reflected else 1-rs
        v*=rp if reflected else 1-rp
    return u+v

L=Path(__file__).resolve().parent
B=L.parents[1]/'2026-12-12/followup/led'
def read(p): return json.loads(p.read_bytes())
def write(name,rows):
    with (L/name).open('w',encoding='utf8',newline='') as f:
        w=csv.DictWriter(f,fieldnames=rows[0].keys())
        w.writeheader()
        w.writerows(rows)

native=read(L/'native-sweep.json')['captures']
core=read(L/'core-final.json')
replay=read(L/'power-replay.json')
original={r['file']:r['rays'][0]['segments'][1:] for r in
          read(L.parents[1]/'2026-12-08/remaining-24/native-led-paired/native-led-paired.json')}
det=read(L.parents[1]/'2026-12-06/continuation/detector-controls/native-detector-components.json')
assert len(native)==len(core)==160 and len(replay)==200 and len(det)==40
assert all(r['status']['succeeded'] and r['status']['errors']==0 for r in native+det)
roundtrips={k:sum(r[k] for r in replay) for k in replay[0] if k.startswith('same')}
raw=[]
for cap,c,p in zip(native,core,replay[:160],strict=True):
    assert p['key']=={k:cap[k] for k in ('file','step')}=={k:c[k] for k in ('file','step')}
    assert p['TotalPowerWatts']==c['power']
    seg=cap['segments'][1:]
    flux=c['segments'][-1]['flux']
    if c['step']==0:
        assert [r['intensity'] for r in seg]==[r['intensity'] for r in original[c['file']]]
    diff=max(abs(r['intensity']-t['flux']) for r,t in zip(seg,c['segments'],strict=True))
    raw.append(dict(angle=cap['angle'],step=cap['step'],rawSegmentMax=diff,
             rawSegmentPass=diff<=1e-12,rawDetector=abs(c['power']-cap['livePower']),
             coreLastVsDetector=abs(flux-c['power']),
             nativeLastVsDetector=abs(seg[-1]['intensity']-cap['livePower']),
             coreLastVsFresnel=abs(flux-independent(cap))))
write('led-power.csv',raw)

# Resolve linearly independent field components, without propagation phase.
x,y,z=.12,.06,1.
d=math.hypot(y,z)
m=math.hypot(x,y,z)
electric=tuple(.6*a+.8*cmath.exp(-1j*math.pi/4)*b for a,b in
               zip((d/m,-x*y/(m*d),-x*z/(m*d)),(0.,z/d,-y/d)))
u,v,w=[abs(t)**2 for t in electric]
components=[1.,u,v,w,u+v,u+w,v+w,u,v,w]
nativeXYZ=math.fsum(r['power'] for r in det if r['polarized'] and r['mirroring']==0 and r['flag'] in (1,2,3))
detrows=[]
for ref,calc in zip(det,replay[160:],strict=True):
    flag,mirror,pol=ref['flag'],ref['mirroring'],ref['polarized']
    assert calc['key']==dict(polarized=pol,flag=flag,mirror=mirror)
    ideal=components[flag] if pol else 1.
    expected=ideal*nativeXYZ if pol and flag else ideal
    cp=calc['TotalPowerWatts']
    dp=abs(cp-ref['power'])
    px=max(abs(a-b) for a,b in zip(ref['pixels'],calc['pixels'],strict=True))
    detrows.append(dict(polarized=pol,flag=flag,mirror=mirror,actual=cp,native=ref['power'],
                rawPower=dp,rawPixel=px,rawPass=max(dp,px)<=1e-12,
                coreVsProjection=abs(cp-ideal),nativeVsProjectedXYZ=abs(ref['power']-expected),
                sameNonzeroPixels=[i for i,v in enumerate(ref['pixels']) if v]!=[] and
                    [i for i,v in enumerate(ref['pixels']) if v]==[i for i,v in enumerate(calc['pixels']) if v]))
write('detector-power.csv',detrows)
summary=dict(roundtrips=roundtrips,maxPixelSumDiff=max(abs(r['TotalPowerWatts']-r['pixelSum']) for r in replay),
    sourceHashes={f:hashlib.sha256((L/f).read_bytes()).hexdigest() for f in ('core-final.json','native-sweep.json')},
    unchangedFromPrior=all((L/f).read_bytes()==(B/f).read_bytes() for f in ('core-final.json','native-sweep.json')),
    ledOriginal=[r for r in raw if r['step']==0],
    ledSweepFailed=sum(not r['rawSegmentPass'] for r in raw),
    ledMax={k:max(r[k] for r in raw) for k in list(raw[0])[2:] if k!='rawSegmentPass'},
    nativeXYZ=nativeXYZ,detectorMax={k:max(r[k] for r in detrows) for k in
        ('rawPower','rawPixel','coreVsProjection','nativeVsProjectedXYZ')},
    detectorSupportMatches=sum(r['sameNonzeroPixels'] for r in detrows),
    polarizedFailed=sum(r['polarized'] and not r['rawPass'] for r in detrows),
    unpolarizedFailed=sum(not r['polarized'] and not r['rawPass'] for r in detrows))
(L/'power-summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
print(json.dumps(summary,indent=2))

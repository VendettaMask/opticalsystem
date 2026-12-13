"""Check ZRD terminal powers versus native error accounting, retaining residuals and the 1e-12 W test."""
from pathlib import Path
import cmath,math,numpy as np,json,gzip
base=Path(__file__).resolve().parent
def powerLoss(e):
    # Incident transverse S direction, projected complex field and vacuum-impedance Fresnel power.
    k=np.asarray(e['direction'])
    n=np.asarray(e['normal'])
    s=np.cross(k,n); norm=np.linalg.norm(s)
    E=np.array(e['field'][::2])+1j*np.array(e['field'][1::2])
    frac=.5 if norm==0 else abs(np.dot(E,s/norm))**2/np.vdot(E,E).real
    cos=abs(np.dot(k,n));inc=e['index'];sub=.7+7j
    q=cmath.sqrt(sub*sub-inc*inc*(1-cos*cos))
    rs=abs((inc*cos-q)/(inc*cos+q))**2
    rp=abs((sub*sub*cos-inc*q)/(sub*sub*cos+inc*q))**2
    return float(e['power']*(1-(frac*rs+(1-frac)*rp)))
def read(name):return json.loads((base/name).read_bytes())
data=read('fields.json')
events=json.loads(gzip.decompress((base/'fields-errors.json.gz').read_bytes()))['errors']
api=data['measurement']['errorPower']
total=math.fsum(e['power']for e in events)
depth=[e for e in events if e['level']>=100]
mirror=[e for e in depth if e['object'] in (2,5,6,7,8,9,10)]
other=[e for e in depth if e not in mirror]
loss=math.fsum(powerLoss(e)for e in mirror)
entry=dict(zrd=total,apiErrorPower=api,rawDelta=total-api,depthCount=len(depth),mirrorCount=len(mirror),otherObjects=[(e['object'],e['status'],e['power'])for e in other],
    mirrorLoss=loss,adjustedDelta=total-loss-api,withinOriginalTolerance=abs(total-loss-api)<1e-12,
    maxInputNormalizationError=max(abs(sum(x*x for x in e['field'])-e['power'])for e in depth))
print(entry)
(base/'field-ledger.json').write_text(json.dumps(entry,indent=2),encoding='utf8')

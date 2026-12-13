"""Generate predictions from lens prescriptions alone. Does not open any measured data."""
import hashlib
import json
from power_order_model import D, mp, here, index, wave, launch, carrier, led

steps=16
modes=['analytic','shifted-sine','shifted-sine-80digit']
rows=[]
def power(e):return mp.fsum(abs(x)**2 for x in e)
def normalize(k):return tuple(x/mp.sqrt(mp.fsum(a*a for a in k)) for x in k)
def save(values):return [mp.nstr(x,80) for x in values]

for step in range(steps):
    wl=D('.00055')
    path=10-step*wl/steps
    k=normalize((D('.12'),D('.06'),D(1)))
    source=launch(k)
    for flag,axes in enumerate(['','x','y','z','xy']):
        result={}
        for mode in modes:
            z=carrier(mode,path,wl)
            selected=[z*e for e,a in zip(source,'xyz') if a in axes]
            detector=power(selected) if flag else D(1)
            result[mode]=save([1,detector])
        rows.append(dict(type='detector',case=flag,step=step,inputs='prescribed',predictions=result))

for number,angle,phi in [(2,60,123),(3,120,17),(4,150,72)]:
    # These are the saved source direction cosines, never the output ray directions.
    original=here.parents[1]/f'2026-12-08/remaining-24/native-led-paired/control-{number}.zmx'
    source=original.read_text('utf-16').split('NSOH NSC_SRAY')[1].split('NSOH')[0]
    values={int(a[1]):D(a[2]) for line in source.splitlines()
            if (a:=line.split()) and a[0]=='NSOD'}
    x,y,z=normalize(tuple(values[i] for i in (6,7,8)))
    for policy,theta,azimuth in [('prescribed',angle,phi),('zmx',mp.degrees(mp.acos(z)),mp.degrees(mp.atan2(y,x)))]:
        wl=wave/1000
        for step in range(steps):
            initial,legs=led(theta,azimuth,shift=step*wl/index/steps)
            result={}
            for mode in modes:
                field=initial
                values=[power(field)]
                for point,opl,transfer in legs:
                    z=carrier(mode,opl,wl)
                    field=tuple(a*z*b for a,b in zip(field,transfer))
                    values.append(power(field))
                # An all-component terminal detector measures transported scalar power.
                result[mode]=save(values+[values[-1]])
            rows.append(dict(type='led',case=angle,step=step,inputs=policy,predictions=result))

assert len(rows)==80+2*48
path=here/'closure-predictions.json'
path.write_text(json.dumps(rows,indent=2),encoding='utf8')
print('prediction SHA256',hashlib.sha256(path.read_bytes()).hexdigest())

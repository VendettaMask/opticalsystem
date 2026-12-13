"""Compare independent propagation orders without fitting the optics to measured power.
Run with Python 3.10+ and mpmath 1.3.0. This is a diagnostic, not a production algorithm.
"""
import csv
import json
import math
from power_order_model import D, mp, here, index, wave, launch, carrier, led

read=lambda p:json.loads(p.read_bytes())
modes=['analytic','sincos','opl-remainder','shifted-sine','shifted-sine-unit','shifted-sine-80digit']
native=read(here.parents[1]/'2026-12-08/remaining-24/native-led-paired/native-led-paired.json')
core=read(here/'core-final.json')
det=read(here.parents[1]/'2026-12-06/continuation/detector-controls/native-detector-components.json')
det_core=read(here/'power-replay.json')[160:]
rows=[]
phases=[]
geometry=[]

def phase_diagnostic(name,flight,opl,wl):
    a=math.tau*float(opl)/float(wl)
    e=D(a+math.pi/2)-D(a)-mp.pi/2
    error=-mp.sin(2*D(a)+e)*mp.sin(e)
    phases.append(dict(case=name,flight=flight,distanceOplMm=float(opl),phaseRad=a,ulpRad=math.ulp(a),
        quarterTurnRoundingRad=float(e),predictedNormError=float(error),
        actualNormError=float(abs(carrier('shifted-sine',opl,wl))**2-1)))


def record(name,flight,mode,power,ideal,observed,product,pixel_error=None):
    rows.append(dict(case=name,flight=flight,mode=mode,idealWatts=mp.nstr(ideal,80),
        nativeWatts=observed,coreWatts=product,predictedWatts=mp.nstr(power,80),
        diffNativeW=float(abs(power-observed)),diffIdealW=float(abs(power-ideal)),
        coreVsIdealW=float(abs(ideal-product)),nativeVsIdealW=float(abs(ideal-observed)),
        pixelErrorW=pixel_error))


for item in native:
    angle=item['angle'];name='LED-'+str(angle)
    start,legs=led(angle,item['phi'])
    ref=item['rays'][0]['segments'][1:]
    app=next(c['segments'] for c in core if c['file']==item['file'] and c['step']==0)
    assert len(legs)+1==len(ref)==len(app)
    for j,(position,opl,_) in enumerate(legs):
        q=ref[j]
        geometry.append(dict(case=name,flight=j+1,
            positionDiffMm=float(mp.hypot(position[0]-mp.hypot(q['x'],q['y']),position[1]-q['z'])),
            oplDiffMm=float(abs(opl-D(q['pathLength'])*q['index']))))
        phase_diagnostic(name,j+1,opl,wave/1000)
    for mode in modes:
        e=x=start
        record(name,1,mode,D(1),D(1),ref[0]['intensity'],app[0]['flux'])
        for j,(_,opl,transfer) in enumerate(legs):
            z=carrier(mode,opl,wave/1000)
            e=tuple(z*a*b for a,b in zip(e,transfer))
            x=tuple(a*b for a,b in zip(x,transfer))
            record(name,j+2,mode,sum(abs(v)**2 for v in e),sum(abs(v)**2 for v in x),
                   ref[j+1]['intensity'],app[j+1]['flux'])

k=(D('.12'),D('.06'),D(1))
field=launch(tuple(a/mp.sqrt(sum(b*b for b in k)) for a in k))
masks=['','x','y','z','xy','xz','yz','x','y','z']
phase_diagnostic('detector',1,D(10),D('.00055'))
for item,app in zip(det,det_core,strict=True):
    if not item['polarized']:continue
    flag=item['flag'];mirror_mode=item['mirroring']
    assert mirror_mode in (0,3)
    # Detector width 8, height 6, pixel pitch 1. Hit (1.2,0.8), with optional XY mirroring.
    bins=[29] if not mirror_mode else [18,21,26,29]
    assert len(item['pixels'])==48
    for mode in modes:
        z=carrier(mode,D(10),D('.00055'))
        ideal=sum(abs(e)**2 for e,axis in zip(field,'xyz') if axis in masks[flag]) if flag else D(1)
        predicted=sum(abs(z*e)**2 for e,axis in zip(field,'xyz') if axis in masks[flag]) if flag else D(1)
        pixel_error=max(float(abs((predicted/len(bins) if i in bins else 0)-v)) for i,v in enumerate(item['pixels']))
        record('component-%s-mirror-%s'%(flag,mirror_mode),1,mode,predicted,ideal,item['power'],app['TotalPowerWatts'],pixel_error)


def write(name,data):
    with (here/name).open('w',encoding='utf8',newline='') as f:
        w=csv.DictWriter(f,fieldnames=data[0]);w.writeheader();w.writerows(data)


def grouped(mode):
    samples=[r for r in rows if r['mode']==mode]
    cases=sorted(set(r['case'] for r in samples))
    return {name:max(max(r['diffNativeW'],r['pixelErrorW'] or 0) for r in samples if r['case']==name) for name in cases}


def summarize(mode):
    errors=grouped(mode)
    selected=[r for r in rows if r['mode']==mode]
    return dict(ledStrictFailures=sum(v>1e-12 for n,v in errors.items() if n.startswith('LED-')),
        componentStrictFailures=sum(v>1e-12 for n,v in errors.items() if n.startswith('component-')),
        maxPixelDiffW=max(r['pixelErrorW'] or 0 for r in selected),
        maxDiffNativeW=max(errors.values()),maxDiffIdealW=max(r['diffIdealW'] for r in selected))


result=dict(index=mp.nstr(index,45),maxGeometryErrorMm=max(r['positionDiffMm'] for r in geometry),
            maxOplErrorMm=max(r['oplDiffMm'] for r in geometry),maxCoreVsAnalyticW=max(r['coreVsIdealW'] for r in rows),
            analyticVsReferenceFixedW=grouped('analytic'),
            requiredPhysicalErrorForPassW={k:v-1e-12 for k,v in grouped('analytic').items() if v>1e-12},
            orders={m:summarize(m) for m in modes})
write('analytic-order.csv',rows)
write('analytic-phase.csv',phases)
write('analytic-geometry.csv',geometry)
(here/'analytic-summary.json').write_text(json.dumps(result,indent=2),encoding='utf-8')
print(json.dumps(result,indent=2))

"""Purely diagnostic comparisons. No value here enters a product calculation or replaces a raw verdict."""
import json,math,struct,pathlib
p=pathlib.Path(__file__).resolve().parent
read=lambda s:json.loads((p/s).read_bytes())
raw=read('native-plate.json')
rows=[tuple(map(float,r.split()[1:])) for r in raw['internalTransmissionRows']]
cast=lambda t:struct.unpack('<f',struct.pack('<f',t))[0]
def gain(c):
    return math.sin(c)**2+math.sin(c+math.pi/2)**2
summary={}
plates=[]
assert len(raw['records'])==15
for wave in sorted({a['wave'] for a in raw['records']}):
    items=[a for a in raw['records'] if a['wave']==wave]
    assert len(items)==3 and all(a['status']['succeeded'] and a['status']['errors']==0 for a in items)
    powers={a['thickness']:a['segments'][2]['intensity'] for a in items}
    assert all(a['segments'][2]['insideOf']==2 for a in items)
    it=powers[26.]/powers[1.]
    lo=max(r for r in rows if r[0]<=wave)
    hi=min(r for r in rows if r[0]>=wave)
    assert lo[1]==hi[1] and lo[2]==hi[2]==25
    agf=lo[1]
    plates.append(dict(wave=wave,catalog=agf,expandedBinary32=cast(agf),observed=it,observedMinusCatalog=it-agf,
        observedMinusExpanded=it-cast(agf),heldOutThicknessResidual=powers[9.5]-powers[1.]*it**(8.5/25)))
summary['independentPlate']=plates
components=read('native-components.json');core=read('component-errors.json')
assert len(components)==len(core)==150
componentResults=[]
for step in range(-1,4):
    data=[(n,c) for n,c in zip(components,core) if n['step']==step]
    assert all(n['flag']==c['flag'] and n['mirroring']==c['mirror'] and n['step']==c['step'] for n,c in data)
    assert all(n['status']['succeeded'] and n['status']['errors']==0 for n,c in data)
    differences=[n['power']-c['TotalPowerWatts'] for n,c in data]
    measured=[n['power'] for n,c in data if n['mirroring']==0]
    factor=gain(math.tau*data[0][0]['distance']/data[0][0]['wavelength'])
    residual=max(abs(n['power']-c['TotalPowerWatts']*(factor if n['flag'] else 1)) for n,c in data)
    componentResults.append(dict(step=step,controls=len(data),passed=sum(c['pass'] for n,c in data),
        rawPixelMax=max(c['pixel'] for n,c in data),rawPowerMax=max(map(abs,differences)),
        rawSignedRange=[min(differences),max(differences)],xyzSum=math.fsum(measured[1:4]),referenceTotal=measured[0],
        phasePrediction=factor,phasePredictionResidual=residual))
summary['detectorComponents']=componentResults
ref=read('projector-64/native-projector-rays.json')
trace=read('projector-64/paired-comparison.json')
plate550=next(q for q in plates if q['wave']==.55)
assert len(ref)==len(trace)==7
probes=[]
for r,c in zip(ref,trace):
    assert r['control']==c['control'] and r['status']['succeeded'] and r['status']['errors']==0
    prediction=1.;maxPhase=0.;maxFlux=0.
    for f,seg in zip(c['flights'],r['segments'][1:]):
        assert f['obj']==seg['hitObj']
        if seg['insideOf']==6:
            prediction*= (plate550['observed']/plate550['catalog'])**(seg['pathLength']/25.)
        maxFlux=max(maxFlux,abs(f['Intensity']*prediction-seg['intensity']))
        phase=math.tau*seg['index']*seg['pathLength']/.00055
        measured=math.fsum(seg['e'+a+b]**2 for a in 'xyz' for b in 'ri')/seg['intensity']
        maxPhase=max(maxPhase,abs(gain(phase)-measured))
        prediction*=gain(phase)
    detectorPower=max(d['total'] for d in c['detectors'])
    detectorPixel=max(d['pixel'] for d in c['detectors'])
    d7r=r['detectors'][1];d7c=c['detectors'][1]
    probes.append(dict(control=r['control'],position=c['position'],direction=c['direction'],path=c['path'],flightPower=c['power'],
        total=detectorPower,pixel=detectorPixel,maxPhaseModelDifference=maxPhase,
        maxPredictedFlightResidual=maxFlux,componentTotalPredictionResidual=abs(d7r['total']-d7c['TotalPowerWatts']*prediction),
        rawPassed=c['position']<=1e-10 and c['direction']<=1e-12 and c['path']<=1e-10 and max(c['power'],detectorPower,detectorPixel)<=1e-12))
summary['projector']=probes
summary['maxima']={k:max(q[k] for q in probes) for k in probes[0] if k not in ('control','rawPassed')}
print(json.dumps(summary,indent=2))
(p/'diagnostics.json').write_text(json.dumps(summary,indent=2),encoding='utf8')

"""Recompute raw and independent power checks from unmodified Zemax controls.
No measurement or calculation here enters a product calculation.
"""
from pathlib import Path
import math, json, hashlib
p=Path(__file__).resolve().parent
read=lambda name:json.loads((p/name).read_text(encoding='utf-8-sig'))
original=p.parents[2]/'2026-12-08/remaining-24/native-led-paired/native-led-paired.json'
ref=json.loads(original.read_bytes())
sweep=read('native-sweep.json')
assert hashlib.sha256(original.read_bytes()).hexdigest()==sweep['referenceSha256']
controls=sweep['captures']
N=sweep['samples']
assert len(controls)==len(ref)*N and N==32
mean=lambda x:math.fsum(x)/len(x)
mx=lambda x:max(map(abs,x))
coords=lambda seg:[seg[a] for a in 'xyz']
k=lambda seg:[seg[a] for a in 'lmn']
def norm2(seg):
    return math.fsum(seg['e'+a+b]**2 for a in 'xyz' for b in 'ri')
def hypothesis(seg,wl):
    phase=2*math.pi*seg['index']*seg['pathLength']/wl
    return math.sin(phase)**2+math.sin(phase+math.pi/2)**2
def inspect(target):
    data=read('core-'+target+'.json')
    assert len(controls)==len(data)
    outputs=[]
    for i,paired in enumerate(ref):
        rows=[]
        for step in range(N):
            actual=data[i*N+step];native=controls[i*N+step]
            assert native['file']==actual['file']==paired['file'] and native['step']==actual['step']==step
            assert native['status']['succeeded'] and native['status']['errors']==0
            flight=native['segments'][1:];fixed=paired['rays'][0]['segments'][1:];core=actual['segments']
            assert len(core)==len(flight)==len(fixed)
            if step==0: assert [f['intensity'] for f in fixed]==[f['intensity'] for f in flight]
            phaseGain=fieldGain=1.;opl=0.;errors=[]
            for index,(f,s) in enumerate(zip(flight,core)):
                assert f['hitObj']==fixed[index]['hitObj']
                opl+=f['index']*f['pathLength']
                model=hypothesis(f,native['ray']['wlUM']*.001)
                measured=norm2(f)/f['intensity']
                errors.append(dict(object=f['hitObj'],position=math.dist(s['point'],coords(f)),
                    direction=math.dist(s['outgoing'],k(flight[min(index+1,len(flight)-1)])),opticalPath=abs(s['opl']-opl),
                    measuredGainError=measured-1,phaseHypothesisError=model-1,phaseModelDifference=abs(model-measured),
                    rawPower=abs(s['flux']-f['intensity']),
                    propagationNormPredictionResidual=abs(s['flux']*fieldGain-f['intensity']),
                    propagationPhasePredictionResidual=abs(s['flux']*phaseGain-f['intensity'])))
                fieldGain*=measured
                phaseGain*=model
            rows.append(dict(step=step,liveDifference=native['livePower']-actual['power'],
                nativeLivePower=native['livePower'],nativeZrdPower=flight[-1]['intensity'],corePower=actual['power'],segments=errors))
        maximums={key:max(v[key] for row in rows for v in row['segments']) for key in
                ['rawPower','position','direction','opticalPath','phaseModelDifference','propagationNormPredictionResidual','propagationPhasePredictionResidual']}
        maximums['nativeLiveComparedWithZrd']=mx([r['nativeLivePower']-r['nativeZrdPower'] for r in rows])
        originalMaximum=max(v['rawPower'] for v in rows[0]['segments'])
        convergence={str(n):mean([r['liveDifference'] for r in rows[::N//n]]) for n in [4,8,16,32]}
        diagnostics=dict(file=paired['file'],angle=paired['angle'],phi=paired['phi'],rawOriginalMaximum=originalMaximum,
            originalPowerPassed=originalMaximum<=1e-12,phaseScanMaxima=maximums,
            signedLiveRange=[min(r['liveDifference'] for r in rows),max(r['liveDifference'] for r in rows)],
            signedLiveAverages=convergence,coreSpread=max(r['corePower'] for r in rows)-min(r['corePower'] for r in rows),
            coreOriginal=rows[0]['corePower'],nativeOriginal=rows[0]['nativeLivePower'])
        print(target,json.dumps(diagnostics))
        outputs.append(dict(**diagnostics,rows=rows))
        assert maximums['position']<=1e-10 and maximums['direction']<=1e-12 and maximums['opticalPath']<=1e-10
        assert maximums['propagationPhasePredictionResidual']<=1e-14 and maximums['phaseModelDifference']<=2e-15
    (p/('phase-analysis-'+target+'.json')).write_text(json.dumps(outputs,indent=2),encoding='utf8')
    return [{k:v for k,v in r.items() if k!='rows'} for r in outputs]
summary=dict(originalPowerGateWatts=1e-12,phaseSteps=N,controls=len(controls),before=inspect('before'),after=inspect('after'))
(p/'phase-analysis.json').write_text(json.dumps(summary,indent=2),encoding='utf8')

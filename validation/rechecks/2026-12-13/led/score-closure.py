"""Compare frozen predictions with each original 1e-12 W gate and 80-digit physical power."""
import csv
import hashlib
import json
from pathlib import Path
from mpmath import mp
mp.dps=80
D=mp.mpf
limit=D('1e-12')
here=Path(__file__).resolve().parent
frozen=(here/'closure-predictions.json').read_bytes()
digest=hashlib.sha256(frozen).hexdigest()
predictions=json.loads(frozen)
controls=json.loads((here/'native-closure.json').read_bytes())
measurements={(kind,r['flag' if kind=='detector' else 'angle'],r['step']):r
              for kind in ('detector','led') for r in controls[kind]}
assert len(measurements)==128
rows=[]
for r in predictions:
    key=r['type'],r['case'],r['step']
    measured=measurements[key]
    assert measured['status']['succeeded'] and measured['status']['errors']==0
    reference=[D(s['intensity']) for s in measured['segments'][1:]]+[D(measured['power'])]
    ideal=list(map(D,r['predictions']['analytic']))
    gap=max(abs(t-v) for t,v in zip(ideal,reference,strict=True))
    for mode,vals in r['predictions'].items():
        trial=list(map(D,vals))
        diff=[abs(t-v) for t,v in zip(trial,reference,strict=True)]
        err=[abs(t-v) for t,v in zip(trial,ideal,strict=True)]
        rows.append(dict(kind=key[0],case=key[1],step=key[2],inputs=r['inputs'],mode=mode,
            nativeMaxFlightW=float(max(diff[:-1])),nativeLiveW=float(diff[-1]),
            nativeMaxW=float(max(diff)),physicalMaxW=float(max(err)),
            nativeWithin=max(diff)<=limit,physicalWithin=max(err)<=limit,
            bothWithin=max(diff+err)<=limit,disjoint=gap>2*limit))
with (here/'closure-comparison.csv').open('w',encoding='utf8',newline='') as f:
    w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)

def score(group):
    peak=max(group,key=lambda r:r['nativeMaxW'])
    return dict(n=len(group),nativePass=sum(r['nativeWithin'] for r in group),
        physicalPass=sum(r['physicalWithin'] for r in group),bothPass=sum(r['bothWithin'] for r in group),
        disjointIntervals=sum(r['disjoint'] for r in group),
        peakCase=[peak[k] for k in ('kind','case','step')],
        maxSegmentErrorW=max(r['nativeMaxFlightW'] for r in group),
        maxLiveErrorW=max(r['nativeLiveW'] for r in group),
        maxNativeErrorW=peak['nativeMaxW'],maxPhysicalErrorW=max(r['physicalMaxW'] for r in group))
summary={'predictionSha256':digest,'nativeSha256':hashlib.sha256((here/'native-closure.json').read_bytes()).hexdigest(),
         'limitWatts':str(limit),'physicalPrecisionDecimalDigits':mp.dps}
for mode in ('analytic','shifted-sine','shifted-sine-80digit'):
    t=[r for r in rows if r['mode']==mode]
    d=[r for r in t if r['kind']=='detector']
    table={'detector':score(d)}
    for policy in ('prescribed','zmx'):
        led=[r for r in t if r['kind']=='led' and r['inputs']==policy]
        assert len(led)==48 and len(d)==80
        table[policy]=dict(led=score(led),all=score(d+led))
        for degree in (60,120,150):
            table[policy][str(degree)]=score([r for r in led if r['case']==degree])
        print(mode,policy,table[policy]['all'])
    summary[mode]=table
(here/'closure-comparison.json').write_text(json.dumps(summary,indent=2),encoding='utf8')

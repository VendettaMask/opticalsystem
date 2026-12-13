"""Compare every launched ray. The workbench uses incoherent Jones modes by default.
Matched replay takes the native source vector only, never the traced positions or powers.
"""
import json,math,gzip
from pathlib import Path
out=Path(__file__).resolve().parent
def load(name):
    return json.loads((out/name).read_text(encoding='utf8'))
ref=json.loads(gzip.decompress((out/'native.json.gz').read_bytes()))
assert ref['closed']
reports=[]
for state in ref['sets']:
    model=load(state['name']+'.json')
    matched=load(state['name']+'-matched.json')
    paths=load(state['name']+'-paths.json')
    assert len(state['rays'])==len(matched)==300 and state['status']['succeeded'] and not state['status']['errors']
    errors=[];pos=[];dir=[];path=[];dp=[]
    native=0;total=0;missing=0;extra=0;compared=0;diff=[]
    for ray,b in zip(state['rays'],matched,strict=True):
        assert ray['count']==1
        hits=ray['hits']
        source=hits[0]['hitObj']
        assert source==b['source']
        native+=sum(q['intensity'] for q in hits if q['hitObj']>=11)
        total+=sum(y['power'] for y in b['detectors'])
        available=list(b['detectors'])
        for j,q in enumerate(hits):
            if q['hitObj']<11:continue
            possible=[y for y in available if y['obj']==q['hitObj']]
            if not possible:missing+=1;continue
            target=[q[c] for c in 'xyz']
            y=min(possible,key=lambda y:math.dist(y['p'],target))
            available.remove(y)
            dp.append(math.dist(y['p'],target))
            errors.append(y['power']-q['intensity'])
            original=[]
            while j>0:
                original.insert(0,hits[j]);j=hits[j]['segmentParent']
            branch=paths[y['hash']]
            assert branch[-1]['p']==y['p'] and branch[-1]['obj']==y['obj']
            opl=0
            for k,(local,h) in enumerate(zip(branch,original,strict=True)):
                opl+=h['pathLength']*h['index']
                if local['obj']!=h['hitObj'] or local['face']!=h['hitFace']:
                    diff.append([local['obj'],local['face'],h['hitObj'],h['hitFace']])
                pos.append(math.dist(local['p'],[h[c] for c in 'xyz']))
                path.append(abs(local['opl']-opl))
                if h['hitObj']==0:
                    dir.append(math.dist(local['k'],[h[c] for c in 'lmn']))
                elif k+1<len(original) and original[k+1]['hitObj']!=0:
                    dir.append(math.dist(local['k'],[original[k+1][c] for c in 'lmn']))
            compared+=1
        extra+=len(available)
    summary=dict(name=state['name'],sources=len(matched),matchedHits=len(errors),maxDetectorDistanceMm=max(dp),
                 maxMatchedPowerErrorW=max(map(abs,errors)),matchedPowerW=total,nativePowerW=native,
                 unpolarizedModelW=model['EnergyBalance']['DetectorPowerWatts'],missing=missing,extra=extra,
                 fullPathsCompared=compared,pointCount=len(pos),maxPointMm=max(pos,default=None),
                 maxDirection=max(dir,default=None),maxOpticalPathMm=max(path,default=None),
                 mismatchedFaces=len(diff),examples=diff[:2])
    print(summary)
    reports.append(summary)
(out/'comparison.json').write_text(json.dumps(reports,indent=2)+'\n')

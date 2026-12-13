"""Compare every registered detector and all saved controls against both isolated Core variants."""
from pathlib import Path
import json,gzip,hashlib
import numpy as np
from itertools import combinations
r=Path(__file__).resolve().parent
def read(name):return json.loads((r/name).read_bytes())
def probes(key,mode):
    if key=='sobol6' and mode=='baseline':
        raw=read('core-before-sobol.json')
        for d in raw['Detectors']:d['grid']=np.sum(list(d['PowerByWavelength'].values()),axis=0)
        return dict(rays=1000000,detectors=raw['Detectors'],EnergyBalance=raw['EnergyBalance'])
    return read('probe/'+key+'-'+mode+'.json')
def metrics(a,b):
    d=b-a
    return dict(powerDelta=float(np.sum(d)),mae=float(np.mean(abs(d))),maximum=float(np.max(abs(d))),rms=float(np.sqrt(np.mean(d*d))))
def stats(metrics):
    return {k:dict(mean=float(np.mean([row[k] for row in metrics])),min=float(np.min([row[k] for row in metrics])),max=float(np.max([row[k] for row in metrics]))) for k in metrics[0]}
def sobol(seed,n):
    a=np.arange(1,n+1,dtype=np.uint32);a^=a>>1
    b=np.zeros_like(a)
    dirs=[i<<(31-j) for j,i in enumerate(seed)]
    for j in range(int(n).bit_length()):
        d=len(seed)
        if j>=d:dirs.append(dirs[j-d]^(dirs[j-d]>>d)^(dirs[j-1] if d==2 else 0))
        b ^= ((a>>j)&1)*dirs[j]
    return b/4294967296.
def ellipse(n):
    u=sobol([1],n);v=sobol([1,1],n);x=2*u-1
    for _ in range(24):
        c=np.sqrt(1-x*x)
        x+=(np.pi*(u-.5)-np.arcsin(x)-x*c)/(2*c)
    return x,(2*v-1)*np.sqrt(1-x*x)
native=read('sobol-native.json')['cases']
full=read('sobol-full.json')['cases'] | read('sobol-color.json')['cases']
repeat=read('sobol-repeat.json')['cases'] if (r/'sobol-repeat.json').exists() else {}
summary={}
for key,case in native.items():
    path=r.parents[3]/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'/case['name']
    assert hashlib.sha256(path.read_bytes()).hexdigest()==case['sha']
    row=summary[key]=dict(name=case['name'],errors=case['test']['errors'],sources={})
    for src,params in case['sources'].items():
        m=np.array([a for a in case['test']['launches'] if a[0]==int(src)])
        # Repeated instances in an array have different transforms; use the first full set only.
        assert len(m)>=64
        x,y=ellipse(64)
        p=params['parameters']
        angle=np.radians(params['pose'][5])
        x1=x*p[5];y1=y*p[6]
        xx=x1*np.cos(angle)-y1*np.sin(angle)
        yy=x1*np.sin(angle)+y1*np.cos(angle)
        pos=np.c_[xx,yy,np.zeros_like(xx)]+m[0,1:4]
        if p[7]<0:
            direction=np.c_[-xx,-yy,np.full(64,-p[7])]
            direction/=np.linalg.norm(direction,axis=1)[:,None]
        else:direction=np.array([0,0,1])
        row['sources'][src]=dict(launched=len(m),checked=64,nominalTranslation=params['pose'][:3],firstPoint=m[0,1:4].tolist(),
            maxAbsPositionMm=float(np.max(abs(m[:64,1:4]-pos))),maxAbsCosine=float(np.max(abs(m[:64,4:7]-direction))),
            intensityMaxAbs=float(np.max(abs(m[:64,7]-p[2]/64))),nativeUniqueWavelengths=len(np.unique(m[:64,8])))
    print(key,'launch',max(a['maxAbsPositionMm'] for a in row['sources'].values()),max(a['maxAbsCosine'] for a in row['sources'].values()))
    if not (r/f'probe/{key}-cdf.json').exists():continue
    modes={k:probes(key,k) for k in ['baseline','cdf']}
    if (r/f'probe/{key}-stratified.json').exists():
        modes['stratified']=probes(key,'stratified')
    assert modes['baseline']['rays']==modes['cdf']['rays']==sum(a['parameters'][1] for a in case['sources'].values())
    row['rays']=modes['cdf']['rays']
    row['balance']={k:q['EnergyBalance'] for k,q in modes.items()}
    row['detectors']={}
    if key=='sobol5':
        # Strict fresh capture stopped on native errors. The archived native reference completed under ignoreErrors and is labelled here.
        archive=read('../../2026-11-29/nsc-edit-trace/zemax-pipes.json')
        row['freshErrors']=full[key]['full']['errors']
        row['archiveTrace']=archive['trace']
        runs={i:[np.array(d['flux'])] for i,d in archive['detectors'].items()}
    else:
        if key=='sobol6':
            orig=read('report.json')['cases']['original']['full']
            runs={i:[np.array(read(f'original-{i}.json'))]for i in orig['detectors']}
        else:
            assert full[key]['sha']==case['sha'] and not full[key]['full']['errors']
            color='-color' if key in ('sobol0','sobol3') else ''
            runs={i:[np.array(read(f'{key}{color}-{i}.json'))]for i in full[key]['full']['detectors']}
        if key in repeat:
            raw=np.frombuffer(gzip.decompress((r/(key+'-native.f64.gz')).read_bytes()),dtype='<f8')
            pos=0
            for batch in repeat[key]['repeats']:
                assert batch['success'] and not batch['errors']
                for i,d in batch['detectors'].items():
                    values=raw[pos:pos+d['count']];pos+=d['count']
                    assert abs(np.sum(values)-d['total'])<1e-8
                    runs[i].append(values)
            assert pos==len(raw)
    assert len(runs)==len(modes['cdf']['detectors'])==len(modes['baseline']['detectors'])
    for j,(obj,grids) in enumerate(runs.items()):
        per=row['detectors'][obj]=dict(count=len(grids[0]),nativePowers=[float(a.sum())for a in grids])
        if len(grids)>1:per['nativePairs']=stats([metrics(a,b)for a,b in combinations(grids,2)])
        for name,probe in modes.items():
            d=probe['detectors'][j]
            g=np.array(d['grid']);assert len(g)==len(grids[0])
            results=[metrics(a,g) for a in grids]
            per[name]=dict(power=float(g.sum()),original=results[0],runs=results,stats=stats(results),versusMean=metrics(np.mean(grids,axis=0),g))
        print(' detector',obj,'n',len(grids),[(name,*(f"{per[name]['stats'][k]['mean']:.6g}" for k in ('powerDelta','mae','maximum')))for name in modes])
(r/'sobol-comparison.json').write_text(json.dumps(summary,indent=2)+'\n')
assert len(summary)==10 and sum(len(v['sources']) for v in summary.values())==14
assert sum(v.get('rays',0) for v in summary.values())==9_301_000
rows=[d for case in summary.values() for d in case.get('detectors',{}).values()]
assert len(rows)==13 and sum(a['count'] for a in rows)==214_602
for detector in rows:
    final=detector.get('stratified',detector['cdf'])
    assert final['original']['mae']<=detector['baseline']['original']['mae']
    assert final['stats']['mae']['mean']<=detector['baseline']['stats']['mae']['mean']

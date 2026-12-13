"""Diagnostic controls only. The original power and tolerance remain untouched."""
import math,csv,json
from pathlib import Path
folder=Path(__file__).resolve().parent
def read(p): return json.loads(p.read_bytes())
fresh=read(folder/'native-closure.json')
det=read(folder.parents[1]/'2026-12-06/continuation/detector-controls/native-detector-components.json')
led=read(folder/'native-sweep.json')['captures']
core=read(folder/'core-final.json')
def sumfield(segment,axes='xyz'):
    return math.fsum(segment['e'+a+b]**2 for a in axes for b in 'ri')
def vec(r,axes): return [r[a] for a in axes]
def save(name,rows):
    with (folder/name).open('w',encoding='utf-8',newline='') as f:
        w=csv.DictWriter(f,fieldnames=rows[0].keys());w.writeheader();w.writerows(rows)
def ranges(rows,names):
    return {k:[min(r[k] for r in rows),max(r[k] for r in rows)] for k in names}
def largest(rows,names):
    return {k:max(abs(r[k]) for r in rows) for k in names}
def minimax_lower_bound(rows,name):
    # Triangle inequality for any phase-independent prediction with this polarization.
    return (max(r[name] for r in rows)-min(r[name] for r in rows))/2
steps=fresh['steps']
assert len(fresh['detector'])==steps*5 and len(fresh['led'])==steps*3
assert all(r['status']['succeeded'] and r['status']['errors']==0 for r in fresh['detector']+fresh['led'])
detector=[]
for i in range(steps):
    rows=[r for r in fresh['detector'] if r['step']==i]
    assert [r['flag'] for r in rows]==list(range(5))
    if i==0:
        for r in rows:
            old=next(o for o in det if o['polarized'] and o['mirroring']==0 and o['flag']==r['flag'])
            assert old['power']==r['power']
    src,end=rows[0]['segments']
    assert all(r['segments']==[src,end] and r['ray']['wlUM']==.55 for r in rows)
    assert end['xybin']==29 and end['intensity']==1
    x,y,z,xy=[r['power'] for r in rows[1:]]
    s=math.fsum((x,y,z));scalar=rows[0]['power']
    detector.append(dict(step=i,distance=end['pathLength'],xybin=end['xybin'],x=x,y=y,z=z,xy=xy,
                scalar=scalar,field=sumfield(end),closureW=s-scalar,scalarVsLast=scalar-end['intensity'],
                fieldVsXYZ=sumfield(end)-s,xyVsXplusY=xy-(x+y),
                componentVsField=max(abs(r['power']-sumfield(end,axes)) for r,axes in zip(rows[1:],['x','y','z','xy'])),
                componentVsInitial=max(abs(r['power']-sumfield(src,axes)) for r,axes in zip(rows[1:],['x','y','z','xy'])),
                normFractionVsInitial=max(abs(r['power']/s-sumfield(src,axes)) for r,axes in zip(rows[1:],['x','y','z','xy'])),
                positionDrift=math.dist(vec(end,'xyz'),[1.2,.8,0])))
save('closure-detector.csv',detector)
result=dict(detector=dict(steps=steps,bin=29,
    ranges=ranges(detector,['closureW','scalar','field','xy']),
    lowerBoundXY=minimax_lower_bound(detector,'xy'),
    maxAbs=largest(detector,['scalarVsLast','fieldVsXYZ','xyVsXplusY','componentVsField','componentVsInitial',
                            'normFractionVsInitial','positionDrift'])),led={})
samples=[]
for angle in (60,120,150):
    baseline=next(r for r in led if r['step']==0 and r['angle']==angle)
    calc=next(r for r in core if r['step']==0 and r['file']==baseline['file'])
    records=[r for r in fresh['led'] if r['angle']==angle]
    assert [r['step'] for r in records]==list(range(steps))
    old=records[0]['segments'][1:]
    for row in records:
        seg=row['segments'][1:]
        final=seg[-1]
        assert row['ray']['wlUM']==.46 and [r['hitObj'] for r in seg]==[r['hitObj'] for r in old]
        assert final['xybin']==old[-1]['xybin']
        first=seg[0]
        # A common phase and any common scale factor do not change the incident polarization.
        # A fixed-angle physical interface must have a fixed flux ratio for this fixed state.
        def transfers(x): return [b['intensity']/sumfield(a) for a,b in zip(x,x[1:])]
        # Diagnose the effect of every pre-interface field norm without modifying a trace.
        g=math.prod(sumfield(a)/a['intensity'] for a in seg[:-1])
        samples.append(dict(angle=angle,step=row['step'],shift=row['shift'],firstDistance=first['pathLength'],
            bin=final['xybin'],live=row['power'],scalar=final['intensity'],field=sumfield(final),
            liveVsScalar=row['power']-final['intensity'],scalarVsCore=final['intensity']-calc['segments'][-1]['flux'],
            firstClosure=sumfield(first)-first['intensity'],lastClosure=sumfield(final)-final['intensity'],
            secondClosure=(sumfield(seg[1])-seg[1]['intensity']) if len(seg)==3 else None,
            fluxResidualAfterFieldGains=final['intensity']-calc['segments'][-1]['flux']*g,
            transferChange=max(abs(a-b) for a,b in zip(transfers(old),transfers(seg))),
            lastFluxChangeAfterFirstFieldRatio=final['intensity']-old[-1]['intensity']*sumfield(first)/sumfield(old[0]),
            positionChange=max(math.dist(vec(a,'xyz'),vec(b,'xyz')) for a,b in zip(seg,old)),
            directionChange=max(math.dist(vec(a,'lmn'),vec(b,'lmn')) for a,b in zip(seg,old))))
    group=[r for r in samples if r['angle']==angle]
    oldSweep=[r['segments'][-1]['intensity'] for r in led if r['angle']==angle]
    assert len(oldSweep)==32
    result['led'][angle]=dict(steps=steps,step0VsOld=group[0]['scalar']-baseline['segments'][-1]['intensity'],
        step0DirectionVsOld=math.dist(vec(old[0],'lmn'),vec(baseline['segments'][1],'lmn')),
        ranges=ranges(group,['firstClosure','lastClosure','scalarVsCore']),
        lowerBoundLast=minimax_lower_bound(group,'scalar'),
        priorSweepLowerBound=(max(oldSweep)-min(oldSweep))/2,
        secondClosure=ranges(group,['secondClosure'])['secondClosure'] if angle!=60 else None,
        maxAbs=largest(group,['transferChange','liveVsScalar','lastFluxChangeAfterFirstFieldRatio',
                              'positionChange','directionChange','fluxResidualAfterFieldGains']))
save('closure-led.csv',samples)
(folder/'closure-summary.json').write_text(json.dumps(result,indent=2),encoding='utf-8')
print(json.dumps(result,indent=2))

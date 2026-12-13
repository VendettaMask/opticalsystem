"""Independent active-wave, sampler and detector checks. Physical powers, no per-image scaling."""
from audit import *
from collections import Counter
waves=read('waves')['cases'];cases=read('tables')
assert set(cases)==set(waves)
for name,v in cases.items():
    assert waves[name]['match'] and v['match'] and v['stored'] and 'error' not in v
    assert v.get('json',True) and v.get('noFtyp',True)
    assert all(r['same'] and r['replay'] for r in v['runs'])
summary=dict(active=Counter(v['active']for v in cases.values()),cases=len(cases),executable=sum(v['canApply']for v in cases.values()),
             configurations=sum(len(v['runs'])for v in cases.values()if v['canApply']),
             layouts=sum(1 for v in cases.values()for r in v['runs'] if r['before'].startswith('{')),
             blocked=[k for k,v in cases.items()if not v['canApply']])
write('table-summary',summary); print(summary)
directions=[1<<31,1<<30]
for k in range(2,32):directions.append(directions[-1]^directions[-2]^(directions[-2]>>2))
def ordinate(index):
    n=index+1;g=n^(n>>1);v=0
    for i,d in enumerate(directions):
        if g&(1<<i):v^=d
    return v/2**32-.5
evidence={}
for k,width in [('inter1',20),('inter3',24),('cube',12),('fringes',20)]:
    records=read(k+'-rays')['rays']
    v=evidence[k]={}
    for r in records:
        seg=r['segments'][0]
        series=v.setdefault(str(seg['hitObj']),[])
        series.append(abs(seg['y']-width*ordinate(len(series))))
    for j,delta in v.items():v[j]=dict(count=len(delta),maxYMillimeters=max(delta))
write('launch',evidence)
print(evidence)
active={}
for k,v in read('active')['cases'].items():
    assert v['full']['success'] and v['full']['errors']==0
    if not (base/(k+'-system.json')).exists() or not (base/(k+'-allrows.json')).exists():continue
    f=read(k+'-system'); old=read(k+'-allrows')
    assert f['rays']==old['rays']==v['full']['launched']
    assert v['sha'].lower()==f['SourceSha256'].lower()
    rows=active[k]=[]
    for i,det in enumerate(v['det']):
        z=read(f'{k}-{det}')
        w=f['detectors'][i]['PixelsX']
        rows.append(dict(id=det,before=stats(old['detectors'][i]['grid'],z,w),after=stats(f['detectors'][i]['grid'],z,w)))
write('active-errors',active)
for mode in ('isolated','official'):
    if not (base/'mems'/(mode+'-directions.json')).exists():continue
    d=read('mems/'+mode+'-directions')
    report=dict(rays=sum(x['n']for x in d),mirrorHits=sum(x['hits']for x in d),hitErrors=sum(x['hitErrors']for x in d),
                maxZ=max(x['maxZ']for x in d),maxDirection=max(x['maxDirection']for x in d),detectors=[])
    calibrated=read('mems/'+mode+'-summary');edited=read('mems/'+mode+'-edited')
    assert calibrated['SourceSha256'].lower()==read('mems/report')['sha']==read('active')['cases']['mems']['sha']
    assert calibrated['count']==edited['count']==100000
    for i in range(3):
        j=i+6;z=read(f'mems-{j}')
        c=calibrated['detectors'][i];w=c['PixelsX']
        edit=edited['detectors'][i]['grid']
        report['detectors'].append(dict(id=j,before=stats(read('mems-system')['detectors'][i]['grid'],z,w),
            after=stats(c['grid'],z,w),edited=stats(edit,read(f'mems/edited-{j}'),w),reopen=stats(edit,read(f'mems/reopened-{j}'),w)))
    write('mems/'+mode+'-errors',report)
if (base/'direct.json').exists():
    controls=read('direct')
    assert len(controls)==12 and all(c['hits']>0 and len(c['sample'])==49 for c in controls)
    print('Geometry controls',len(controls),'hits',sum(c['hits']for c in controls))
for k,rows in active.items():print(k,[(r['id'],r['before']['bias'],r['after']['bias'])for r in rows])
if (base/'native-led.json').is_file():
    led={}
    for k in ('simple','led'):
        if not (base/(k+'-original.json')).exists():continue
        ref=read('native-led')['cases'][k]
        rows=led[k]=[]
        factor=683*.2978504 if k=='simple' else 1.
        for stage in ['original','edited','reopened']:
            if not (base/(k+'-'+stage+'.json')).exists():continue
            f=read(k+'-'+stage)
            assert f['SourceSha256'].lower()==ref['sha'].lower()
            count=f['LaunchedRays'];assert count==ref[stage]['count']==1000000
            assert all(abs(x*1000-y['Nanometers'])<1.e-9 for x,y in zip(ref[stage]['waves'],f['Wavelengths'],strict=True))
            q=f['detectors'][0];flux=list(q['flux'].values());det=[sum(a)for a in zip(*flux,strict=True)]
            assert abs(math.fsum(det)-q['TotalPowerWatts'])<1.e-8
            assert abs(ref[stage]['source']-f['EnergyBalance']['SourcePowerWatts']*factor)<1.e-8
            native=read('native-'+k+'-'+stage)
            rows.append(dict(stage=stage,rayCount=count,watts=stats(det,[q/factor for q in native],q['PixelsX']),
                             nativeUnits=stats([p*factor for p in det],native,q['PixelsX']),factor=factor,
                             nativeErrors=ref[stage]['errors'],nativeIgnoreErrors=ref['ignoreErrors']))
            if k=='led':
                historical=base.parent.parent/'2026-12-08/remaining-24/core-final-no-reduction/core-led-full.json'
                if historical.exists():
                    h=next(x for x in json.loads(historical.read_bytes()) if x['stage']==stage)
                    hdet=[sum(a)for a in zip(*h['detectors'][0]['flux'].values(),strict=True)]
                    rows[-1]['historicalDec8Watts']=stats(hdet,native,q['PixelsX'])
                strict=read('native-led')['cases']['led-strict'][stage]
                rows[-1]['strictPartial']=dict(nativeErrors=strict['errors'],nativePower=strict['power'],
                    stats=stats(det,read('native-led-strict-'+stage),q['PixelsX']))
        if len(rows)==3:assert read(k+'-edited')==read(k+'-reopened')
        print(k,[(r['stage'],r['watts']['bias'],r['watts']['mae'],r['watts']['max'])for r in rows])
    write('led-errors',led)

"""Keep every raw dead segment including secondary locations, finite budgets and API differences."""
from pathlib import Path
import numpy as np,json,gzip,collections,math
from totals import base,core,refs,summary,read,sha
out={}
def group(rows):
    return dict(count=len(rows),watts=math.fsum(x['power']for x in rows))
for name in ['sweep','repeat','fields']:
    if not (base/(name+'.json')).exists():continue
    data=read(base/(name+'.json'))
    assert data['sha']==sha
    if name=='fields':data['cases']=dict(fields=dict(data,distance=data['properties']['GlueDistanceInLensUnits']))
    for key,row in data['cases'].items():
        q=row['measurement']
        assert q['count']==1_000_000 and q['progress']==100 and q['success']
        grid=np.frombuffer(gzip.decompress((base/(key+'-power.bin.gz')).read_bytes()),'<f8').reshape(180,181)
        distance=row['properties']['GlueDistanceInLensUnits']
        assert distance==row['distance'] and row['properties']['MinimumRelativeRayIntensity']==1e-6
        r=out[key]=dict(distance=distance,rayCount=q['count'],detector=float(grid.sum()),apiErrorPower=q['errorPower'],deadThreshold=q['threshold'],
            coreVsNative=summary(core[0],grid),originalNativeVsRepeat=summary(refs[0],grid))
        errors=base/(key+'-errors.json.gz')
        if not errors.exists():r['missingZrd']=True;continue
        j=json.loads(gzip.decompress(errors.read_bytes()))
        assert j['rayCount']==1_000_000
        rows=j['errors']
        assert len(rows)==j['errorCount']
        groups=collections.defaultdict(list)
        for e in rows:
            x,y,z=e['endpoint']
            gap=2-math.hypot(x,y)
            if e['level']>=100:g='depthLimit'
            elif e['object']==1 and e['face']==2 and 0<=z-3 and abs(gap)<=distance:g='bodyRim'
            elif e['object']==1 and e['face']==1 and abs(gap)<=distance:g='bodyFrontRim'
            elif e['object']==2 and e['face']==1 and abs(.5-math.hypot(x,y))<=distance:g='dieFrontRim'
            elif e['object']==2 and e['face']==2 and min(abs(.3-math.hypot(x,y)),abs(2.5-math.sqrt(.91)-z))<=distance:g='dieRearRim'
            elif e['object']==2 and e['face']==0 and max(abs(.5-math.hypot(x,y)),abs(2.5-math.sqrt(.91)-z))<=distance:g='dieShoulder'
            elif e['object'] in (8,5) and abs(math.hypot(x, y+(.7 if e['object']==8 else -.7))-.15)<=distance:g='electrodeRim'
            elif e['object'] in (7,10) and min(abs(abs(y)-.2),abs(abs(y)-.5))<=distance:g='wireRim'
            else:g='other'
            groups[g].append(e)
        r['allErrors']=group(rows)
        r['zrdMinusApi']=r['allErrors']['watts']-q['errorPower']
        r['absoluteDifferenceBelow1eMinus12']=abs(r['zrdMinusApi'])<1e-12
        r['byReason']={k:group(v) for k,v in groups.items()}
        r['byObjectAndFace']={f'{o}-{f}':group([x for x in rows if x['object']==o and x['face']==f])for o,f in sorted(set((x['object'],x['face'])for x in rows))}
        if groups['bodyRim']:
            points=np.array([e['endpoint']for e in groups['bodyRim']]);gap=2-np.hypot(points[:,0],points[:,1])
            r['rim']=dict(theoreticalMaxDz=math.sqrt(distance*(4-distance)),observedMaxDz=float(points[:,2].max()-3),minGap=float(gap.min()),maxGap=float(gap.max()),
                powerFraction=r['byReason']['bodyRim']['watts']/r['allErrors']['watts'])
        print(key,r['byReason'],r['zrdMinusApi'],r['coreVsNative']['mae'],r['coreVsNative']['peak'])
if (base/'replay.json').exists():
    replay=read(base/'replay.json');out['replay']=dict(core=replay['coreSha'],detector=replay['grid'])
    for key in sorted(set(x['key']for x in replay['replay'])):
        rows=[x for x in replay['replay'] if x['key']==key]
        points=out['replay'][key]=dict(count=len(rows),rightFace=sum(r['rightObject']and r['FaceNumber']==2 for r in rows),delta=max(x['maximum']for x in rows),
            closure=max(abs(x['closure'])for x in rows),hit=sum(x['detector']>0 for x in rows))
        print('replay',key,points)
if (base/'replay-fixed.json').exists():
    rep=read(base/'replay-fixed.json')
    out['fixedReplay']=dict(core=rep['coreSha'],detector=rep['grid'])
    assert rep['SourceSha256'].lower()==sha
    for key in sorted(set(x['key']for x in rep['replay'])):
        rows=[x for x in rep['replay'] if x['key']==key]
        assert all(r['rightObject']and r['FaceNumber']==2 and r['detector']>0 for r in rows)
        points=out['fixedReplay'][key]=dict(count=len(rows),delta=max(x['maximum']for x in rows),closure=max(abs(x['closure'])for x in rows),
             previouslyMissed=[dict(ray=old['ray'],before=old['maximum'],after=now['maximum'])for old,now in zip(replay['replay'],rep['replay']) if old['key']==key and not old['rightObject']])
if (base/'led-fixed.json').exists():
    fixed=read(base/'led-fixed.json')
    assert fixed['LaunchedRays']==1_000_000 and fixed['SourceSha256'].lower()==sha
    grid=np.array(list(fixed['detectors'][0]['flux'].values())).sum(axis=0).reshape(180,181)
    out['fixedFull']=dict(core=fixed['hash'],launches=fixed['LaunchedRays'],branches=fixed['TotalBranchCount'],power=float(grid.sum()),vsBaseline=summary(grid,core[0]),
        nativeOriginal=summary(grid,refs[0]),closure=fixed['EnergyBalance'])
    print(out['fixedFull'])
    pairs=out['beforeAndAfter']={}
    def compare(key,ref):
        assert ref.size==core[0].size==grid.size==181*180 and np.isfinite(ref).all()
        before=summary(core[0],ref);after=summary(grid,ref)
        pairs[key]=dict(before=before,after=after,maeDelta=after['mae']-before['mae'])
    compare('archived',refs[0])
    for key in ('ordinary','higher-budget','dist6','dist8','dist10','tight8','tight10','tight12','repeat8','repeat10','fields'):
        path=base/(key+'-power.bin.gz')
        if path.exists():compare(key,np.frombuffer(gzip.decompress(path.read_bytes()),'<f8').reshape(180,181))
(base/'analysis.json').write_text(json.dumps(out,indent=2),encoding='utf8')

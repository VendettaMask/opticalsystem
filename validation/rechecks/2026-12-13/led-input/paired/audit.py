"""Complete direct comparisons. No fitting, omitted cells, reseeding, or reference substitution."""
from pathlib import Path
from itertools import combinations
import json,gzip,hashlib
import numpy as np

here=Path(__file__).resolve().parent
base=here.parent
crystal=base.parent/'crystal'
total=base.parent/'led-total'
repo=base.parents[3]
def read(path): return json.loads(path.read_bytes())
def sha(path): return hashlib.sha256(path.read_bytes()).hexdigest().upper()
def write(path, data): (here/path).write_text(json.dumps(data,indent=2,allow_nan=False)+'\n',encoding='utf-8')
def grid(x):
    a=np.asarray(x,dtype='<f8').reshape(180,181)
    assert np.isfinite(a).all() and (a>=0).all()
    return a
def stats(a,b):
    delta=a-b
    d=np.abs(delta)
    az,rad=np.unravel_index(int(d.argmax()),d.shape)
    return dict(count=d.size,deltaW=float(delta.sum()),maeW=float(d.mean()),rmsW=float(np.sqrt((delta**2).mean())),
        peakW=float(d.max()),peakAzimuth=int(az),peakRadial=int(rad),different=int((d!=0).sum()))

model=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX'
source=sha(model)
assert source=='4BD31577EC3FFD4DEF9FD8F1F87158CEE3B1D930ECB8DECBDAD8DED55EF3ACE1'
build=read(here/'build.json')
variants=('before','after','control','split','control-off','split-off')
hashes={k:sha(here/'bin'/k/'OpticalSystemDesign.Core.dll') for k in variants}
assert hashes['before']=='AF2213245AC2A172B6E7DE93FACCF5F378A316F4128C0EB56CAE8D825807393A'
assert hashes['after']=='C163EF88770F9EC44912F55BDA601BD2FE3E1F9553F1B9EA34848B25609CDB1B'
assert hashes['control']==hashes['control-off'] and hashes['split']==hashes['split-off']
for k in variants:
    assert sha(here/'bin'/k/'Full.dll')==build['hostOff' if k.endswith('-off') else 'hostOn']

def collect_prefix():
    launches={}; info=dict()
    for k in variants[:4]:
        path=here/'bin/prefix'/k/'data.json'
        obj=read(path)
        assert obj['hash']==hashes[k] and obj['TraceSettings']['RandomSeed']==1
        if launches: assert settings==obj['TraceSettings']
        settings=obj['TraceSettings']
        rows=launches[k]=obj['Rays']
        assert len(rows)==8192
        idx=[r['Cursor'] for r in rows]
        assert np.all(np.diff(idx)>=6)
        lit=np.array([r['Point'] for r in rows])
        dirs=np.array([r['End'] for r in rows])-lit
        dirs/=np.linalg.norm(dirs,axis=1,keepdims=True)
        info[k]=dict(sha=sha(path),earlyRows=rows[:7],lastCursor=idx[-1],extraDraws=idx[-1]-6*(len(rows)-1),
            positions=lit.mean(axis=0).tolist(),directions=dirs.mean(axis=0).tolist(),
            maxDirectionReconstructionError=max(v['DirectionDifference'] for v in rows),
            shortWaveCount=sum(v['Wave']==460 for v in rows))
    assert info['split']['extraDraws']==0
    def compare(field):
        changed=[i for i,(a,b) in enumerate(zip(launches['before'],launches['after']))if a[field]!=b[field]]
        return dict(count=len(changed),first=changed[0] if changed else None)
    assert launches['control']==launches['after']
    return dict(n=8192,settings=settings,data=info,beforeAfter={k:compare(k)for k in launches['before'][0]})
prefix=collect_prefix()
write('prefix.json',prefix)

refs={};audit={}
def capture(name,path,record,group):
    assert record['success'] and record['count']==1_000_000
    if path.suffix=='.json':
        a=grid(read(path));power=record['power'];dead=record['errors']
    else:
        assert record['ignoreErrors'] and record['progress']==100
        a=grid(np.frombuffer(gzip.decompress(path.read_bytes()),'<f8'))
        power=record['detectorPower'];dead=record['errorPower']
    refs[name]=a
    audit[name]=dict(file=path.relative_to(base.parent).as_posix(),sha=sha(path),group=group,
            apiDeadW=dead,apiW=power,gridW=float(a.sum()),gridMinusApiW=float(a.sum()-power))
metadata=read(crystal/'native-led.json')['cases']
assert metadata['led']['sha'].upper()==source and metadata['led']['ignoreErrors']
for k in ('original','edited','reopened'):
    capture(k,crystal/f'native-led-{k}.json',metadata['led'][k],
        'r10_original' if k=='original' else 'r11_edited')
strict={k:metadata['led-strict'][k]for k in ('original','edited','reopened')}
for kind in ('native','sweep','fields','repeat','distance'):
    meta=read(total/f'{kind}.json')
    assert meta['sha'].upper()==source
    for name,r in meta.get('cases',dict(fields=meta)).items():
        q=r.get('measurement',r)
        if q.get('count')!=1_000_000:continue
        if name=='strict':
            strict[name]=q
            continue
        props=r.get('properties',{})
        glue=props.get('NonSequentialData',props).get('GlueDistanceInLensUnits',1e-6)
        if name=='higher-budget':group='higher_budget'
        elif glue!=1e-6:group=f'alternative_glue_{glue:g}'
        else:group='r10_original'
        capture(name,total/f'{name}-power.bin.gz',q,group)
        audit[name]['saveZrd']=q['saveRays']
assert len(refs)==14 and len(strict)==4
nominal={'original','ordinary','dist6','fields'}
assert set(k for k in refs if audit[k]['group']=='r10_original')==nominal
def repeatability(keys):
    pairs={}
    for a,b in combinations(keys,2):
        pairs[a+'-'+b]=stats(refs[a],refs[b])
    power=[audit[k]['gridW']for k in keys]
    return dict(captures=keys,minW=min(power),maxW=max(power),spanW=max(power)-min(power),
                pairwise=pairs,meanPairwiseMae=float(np.mean([v['maeW'] for v in pairs.values()])))
repeatability_report=dict()
for g in sorted(set(r['group']for r in audit.values())):
    cases=[k for k in refs if audit[k]['group']==g]
    if len(cases)>1: repeatability_report[g]=repeatability(cases)
repeatability_report['r10_no_zrd']=repeatability(['original','ordinary'])
repeatability_report['r10_save_zrd']=repeatability(['dist6','fields'])
write('native-spread.json',dict(nominal=source,records=audit,abortedStrict=strict,
                                 groups=repeatability_report))
def detector(doc):
    d=doc['detectors'][0]
    assert len(doc['detectors'])==1 and (d['PixelsX'],d['PixelsY'])==(181,180)
    assert doc['SourceSha256']==source and doc['LaunchedRays']==1_000_000
    return grid(np.asarray(list(d['flux'].values())).sum(axis=0))
def stable(doc):
    return {k:v for k,v in doc.items()if k!='hash'}
def fields(doc):
    return dict(branches=doc['TotalBranchCount'],hits=sum(sum(v)for v in doc['detectors'][0]['hits'].values()),
                balance=doc['EnergyBalance'],waveW={k:float(np.sum(v))for k,v in doc['detectors'][0]['flux'].items()})
data={};frames={};results={}
for k in variants:
    stages=('fixed',) if k.endswith('-off') else (('fixed','edited','reopened') if k in ('control','split') else ('fixed','edited'))
    data[k]={};frames[k]={};results[k]={}
    for stage in stages:
        f=here/'bin'/k/f'led-{stage}.json'
        doc=data[k][stage]=read(f)
        assert doc['hash']==hashes[k]
        a=frames[k][stage]=detector(doc)
        results[k][stage]=dict(sha=sha(f),gridW=float(a.sum()),**fields(doc))
    if 'reopened' in stages: assert data[k]['edited']==data[k]['reopened']
    if 'edited' in stages: assert np.array_equal(frames[k]['fixed'],frames[k]['edited'])
for stage in ('fixed','edited'):
    assert data['after'][stage]==read(base/f'led-{stage}.json')
    assert stable(data['control'][stage])==stable(data['after'][stage])
assert stable(data['control-off']['fixed'])==stable(data['split-off']['fixed'])
assert np.array_equal(detector(read(total/'led-fixed.json')),frames['before']['fixed'])
def archive(a):
    buf=a.astype('<f8').tobytes()
    digest=hashlib.sha256(buf).hexdigest()
    path=here/(digest+'.f64.gz')
    if not path.exists():
        path.write_bytes(gzip.compress(buf,mtime=0))
    assert gzip.decompress(path.read_bytes())==buf
    return digest
for k,group in frames.items():
    for stage,frame in group.items():
        results[k][stage]['gridSha']=archive(frame)
def compare_cases(before,after):
    scores={}
    for name,b in refs.items():
        stage='fixed'
        if name in ('edited','reopened'): stage=name if name in frames[before] else 'edited'
        pre,post=frames[before][stage],frames[after][stage]
        x,y=stats(pre,b),stats(post,b)
        scores[name]=dict(sourceStage=stage,before=x,after=y,change={key:y[key]-x[key] for key in ('maeW','rmsW','peakW','deltaW')},
             maeNotWorse=y['maeW']<=x['maeW'],absolutePowerNotWorse=abs(y['deltaW'])<=abs(x['deltaW']))
    return scores
summary=dict(source=source,build=build,cores=hashes,outputs=results,
    conic=compare_cases('before','after'),separateRandom=compare_cases('control','split'),
    scatteringOffIdentical=True,controlEqualsAfterExcludingDllHash=True)
write('paired.json',summary)
for group in ('conic','separateRandom'):
    rows=summary[group]
    print(group,'non-worse',sum(q['maeNotWorse']for q in rows.values()),'of',len(rows))
    for target,q in rows.items():
        print(target,*(q['after'][k] for k in ('maeW','peakW','deltaW')),q['change']['maeW'])

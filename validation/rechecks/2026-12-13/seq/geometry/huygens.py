from pathlib import Path
import csv,hashlib,json,zipfile
import gzip
import numpy as np
g=Path(__file__).resolve().parent
root=g.parents[4]
study=root/'artifacts/validation/accuracy-20261212/study'
read=lambda p:json.loads(p.read_bytes())
rows=read(study/'rows.json')
models=read(study/'models.json')
old=read(g/'obj/huygens-original.json')
new=read(g/'obj/huygens-corrected.json')
eligible={};bench=[];centers=[];identity={}
for fp in ['menu-frozen-differences-disposition/dense-diffraction-verification.json','menu-frozen-close-disposition/dense-and-grid-verification.json']:
    p=root/'validation/rechecks/2026-11-08'/fp
    for r in read(p)['rows']:
        if 'Huygens' in r['analysis'] and r['index']!=498:
            eligible[r['index']]=r,p.parent/'formal-replay.zip'
def native(b,raw):
    x=json.loads(b)
    if x['dataGrids']:
        d,=x['dataGrids']
        assert d['nx']==d['ny']==32 and d['dx']==d['dy']==.25 and d['minX']==d['minY']==-4
        return None,np.array(d['values']).reshape(1,-1)
    if x['dataSeries']:
        d,=x['dataSeries']
        return np.array(d['x']),np.array(d['y']).T
    if not raw:return None,None
    v=[s.split() for s in raw.decode('utf-16').splitlines()]
    a=np.array([s for s in v if len(s)==3 and s[0].isdigit()],float)
    assert a.shape==(33,3) and a[-1,1]==4 and a[0,1]==-4
    return a[:-1,1],a[:-1,2].reshape(1,-1)
def local(row):
    if 'grid' in row:return None,np.array(row['grid']).reshape(1,-1)
    if 'seriesList' in row:
        if row['name']=='Huygens PSF':return None,np.array([[q['value'] for q in row['seriesList'][0]['points']]])
        return np.array([q['x'] for q in row['seriesList'][0]['points']]),np.array([[q['y'] for q in f['points']]for f in row['seriesList']])
    return np.array(row['curves'][0]['x']),np.array([v['y'] for v in row['curves']])
def one(i,n,prior,current,nativeData):
    x,target=nativeData;u,a=local(prior);v,b=local(current)
    if target is None:return
    if x is not None:
        assert np.max(abs(x-u))<1e-10 and np.max(abs(x-v))<1e-10
    assert target.shape==a.shape==b.shape and all(np.all(np.isfinite(arr)) for arr in [a,b,target])
    p=next(iter(eligible[i][0]['originalGates'].values())) if i in eligible else None
    def metrics(m):
        delta=np.abs(m-target)
        ratios=np.sqrt((delta**2).mean(axis=1))/np.maximum(abs(target).max(axis=1),p['absolute'] if p else 1e-5)
        gate='-'
        if p:gate=all(np.all(e<=p['absolute']+p['relative']*abs(k)) or r<=p['nrmse'] for e,k,r in zip(delta,target,ratios))
        return [delta.max(),delta.mean(),ratios.max(),gate]
    result=[i,n,rows[i-1]['key'],target.size,*metrics(a),*metrics(b),np.max(abs(a-b))]
    bench.append(result)
    if n==32:
        identity[str(i)]=dict(source=current['source'],configuration=current['configuration'],
            nativeActualValuesSha256=hashlib.sha256(target.astype('<f8').tobytes()).hexdigest())
    if p:print(i,n,'max %g -> %g, MAE %g -> %g, pass %s'%(result[4],result[8],result[5],result[9],result[11]))
for key,cur in new.items():
    if key=='assembly':continue
    i=int(key);r=rows[i-1]
    assert cur['source'].lower()==old[key]['source'].lower()==models[r['lensIndex']-1]['sourceSha256'].lower()
    place=Path(r['legacyPath'])/'native'
    raw=(place/'data.txt').read_bytes() if 'Cross' in r['key'] else None
    one(i,32,old[key],cur,native((place/'data.json').read_bytes(),raw))
def blob(s):
    b=zipfile.ZipFile(root/s['archive']).read(s['member']) if 'archive' in s else (root/s['path']).read_bytes()
    assert hashlib.sha256(b).hexdigest()==s['sha256']
    return b
for i,(r,path) in eligible.items():
    for tier in r['nativeReferences']:
        n=tier['tier']
        files=tier['files']
        with zipfile.ZipFile(path) as z:
            b=z.read(next(k for k in z.namelist() if k.endswith(f'{i}-{n}/data.json')))
            assert hashlib.sha256(b).hexdigest()==next(c['dataSha256'] for c in r['currentReferences'] if c['pupilSampling']==n)
        if i in (347,369):
            current=read(g/'dual-zone-corrected.json')[f'{i}-{n}']
        else:
            batch=read(g/f'obj/huygens-corrected-{n}.json')
            assert batch['assembly']==new['assembly']
            current=batch[str(i)]
        assert current['source']==new[str(i)]['source']
        one(i,n,json.loads(b),current,native(blob(files['data.json']),blob(files['data.txt']) if 'Cross' in r['analysis'] else None))
        if i in (448,2162):
            grid=next(ref for ref in eligible[i-4][0]['nativeReferences'] if ref['tier']==n)
            center=np.array(json.loads(blob(grid['files']['data.json']))['dataGrids'][0]['values'])[16]
            original=local(json.loads(b))[1][0]
            actual=local(current)[1][0]
            assert np.array_equal(actual,local(batch[str(i-4)])[1].reshape(32,32)[16])
            e1,e2=abs(original-center),abs(actual-center)
            assert e2.max()<e1.max() and e2.mean()<e1.mean()
            centers.append([i,n,len(center),e1.max(),e2.max(),e1.mean(),e2.mean()])
with (g/'huygens.csv').open('w',newline='') as f:
    csv.writer(f).writerows([['id','pupil','analysis','samples','oldMax','oldMAE','oldNRMSE','oldGate','newMax','newMAE','newNRMSE','newGate','maxChange'],*bench])
assert sum(r[11] is True for r in bench)==3*len(eligible)
assert all(r[9]<r[5] for r in bench if r[11] is True)
with (g/'center-row.csv').open('w',newline='') as f:
    csv.writer(f).writerows([['id','pupil','samples','oldMax','newMax','oldMAE','newMAE'],*centers])
info=dict(assemblyBefore=old['assembly'],assemblyAfter=new['assembly'],sources=identity)
(g/'huygens-inputs.json').write_text(json.dumps(info,indent=2))
selected={i:new[str(i)] for i in eligible}
for tier in (512,1024,2048):
    selected[str(tier)]=read(g/f'obj/huygens-corrected-{tier}.json')
(g/'huygens-output.json.gz').write_bytes(gzip.compress(json.dumps(selected).encode(),mtime=0))

"""Compare original physical coordinates, retaining independent source and reference hashes."""
import csv
from decimal import Decimal as Q, getcontext
import gzip
import hashlib
import json
from pathlib import Path
import zipfile

import numpy as np

g=Path(__file__).resolve().parent
root=g.parents[4]
study=root/'artifacts/validation/accuracy-20261212/study'
load=lambda p:json.loads(p.read_bytes())
sha=lambda b:hashlib.sha256(b).hexdigest()
req=load(study/'rows.json')
models=load(study/'models.json')
archive=root/'validation/rechecks/2026-11-07'

getcontext().prec=80
old,new=(load(g/f'pupil-cases-{t}.json')['cases'] for t in ('footprint','pupil'))
assert len(old)==len(new)==63
checks=[]
for a,b in zip(old,new):
    assert a['raw']==b['raw']==a['diameter']==a['reopen']
    assert a['hstop']==b['hstop']==5 and b['diameter']==b['reopen']
    if abs(b['q'])>=1:
        assert a==b
        continue
    factor={'paraxial':Q(1),'sphere':Q(b['n'])-1,'mirror':Q(-2)}[b['family']]
    exact=10/(1-10*factor/Q(b['q']))
    before,after=(abs(Q(r['diameter'])-exact) for r in (a,b))
    assert after<before and after<Q('1e-21')
    checks.append([b['family'],b['q'],b['t'],a['diameter'],b['diameter'],exact,before,after])
assert len(checks)==36
with (g/'pupil-cases.csv').open('w',newline='') as stream:
    w=csv.writer(stream)
    w.writerow(['method','powerScaleMm','trackMm','beforeMm','afterMm','analyticMm','beforeAbsoluteMm','afterAbsoluteMm'])
    w.writerows(checks)

def sample(tag,tier=0):
    suffix=f'-{tier}' if tier else ''
    return load(g/f'obj/huygens-pencil-{tag}{suffix}.json')

prior,current=sample('pupil'),sample('final')
assert len(prior)==len(current)==115 and set(prior)==set(current)
measurements=[]
identity={}
saved={}
def compare(i,n,reference,before,after,original):
    assert before.shape==after.shape==reference.shape
    assert np.isfinite([reference,before,after]).all()
    x,y=abs(before-reference),abs(after-reference)
    measurements.append([i,n,reference.size,x.max(),y.max(),x.mean(),y.mean(),abs(before-after).max()])
    reqid=f'{i}-{n}'
    identity[reqid]=dict(sha256=sha(original),source=prior[str(i)]['source'])
    if i in (944,946,948,950,953):
        saved[reqid]=dict(before=before.tolist(),after=after.tolist())

def section(raw,curves):
    lines=[s.split() for s in raw.decode('utf-16').splitlines()]
    a=np.array([s for s in lines if len(s)==3 and s[0].isdigit()],float)
    assert a.shape==(33,3) and a[-1,1]==4 and a[0,1]==-4
    assert (a[-2,1]-a[0,1])/(a[-1,1]-a[0,1])>=.95
    for curve in curves:
        assert np.array_equal(curve['x'],a[:-1,1])
    return a[:-1,2],np.array(curves[0]['y']),np.array(curves[1]['y'])

for key,r in current.items():
    if key=='assembly':continue
    i=int(key)
    row=req[i-1]
    assert prior[key]['source'].lower()==r['source'].lower()==models[row['lensIndex']-1]['sourceSha256'].lower()
    case=prior[key],r
    loc=Path(row['legacyPath'])/'native'
    raw=(loc/'data.json').read_bytes()
    doc=json.loads(raw)
    if i==944:
        n=np.array(doc['dataGrids'][0]['values'],float)
        a,b=(np.array(v['xy']) for v in case)
        assert np.array_equal(a[:,:2],b[:,:2])
        x,y=np.rint(a[:,:2]*31+32).astype(int).T
        assert len(set(zip(y,x)))==np.isfinite(n).sum()==3001
        assert np.max(abs((x-32)/31-a[:,0]))<1e-14 and np.max(abs((y-32)/31-a[:,1]))<1e-14
        compare(i,64,n[y,x],a[:,2],b[:,2],raw)
    elif 'grid' in r:
        a=doc['dataGrids'][0]
        assert a['nx']==a['ny']==32 and a['dx']==a['dy']==.25 and a['minX']==a['minY']==-4
        compare(i,32,np.array(a['values']).ravel(),*(np.array(v['grid']) for v in case),raw)
    elif doc['dataSeries']:
        n=doc['dataSeries'][0]
        assert all(np.max(abs(np.array(t['x'])-n['x']))<1e-10 for v in case for t in v['curves'])
        compare(i,32,np.array(n['y']).T,*(np.array([t['y'] for t in v['curves']]) for v in case),raw)
    else:
        raw=(loc/'data.txt').read_bytes()
        compare(i,32,*section(raw,[v['curves'][0] for v in case]),raw)

with zipfile.ZipFile(archive/'dense-huygens-conic/numeric-controls.zip') as z:
    for n in (128,256,512,1024,2048,4096):
        curves=[]
        for tag,base in (('pupil',prior),('final',current)):
            q=sample(tag,n)
            assert q['assembly']==base['assembly'] and q['950']['source']==base['950']['source']
            curves.append(q['950']['curves'][0])
        raw=(archive/'residual-reference-followup/native/950-4096/data.txt').read_bytes() if n==4096 else z.read(f'native/950-{n}/data.txt')
        compare(950,n,*section(raw,curves),raw)
assert len(measurements)==120
for r in measurements:
    if r[0] in (944,946,948,950,953):
        assert r[4]<1e-5 and r[6]<r[5]
    else:
        assert r[-1]<1e-11
with (g/'pencil.csv').open('w',newline='') as stream:
    w=csv.writer(stream)
    w.writerow(['id','sampling','points','beforeMax','afterMax','beforeMAE','afterMAE','changeMax'])
    w.writerows(measurements)
(g/'pencil-identities.json').write_text(json.dumps(dict(before=prior['assembly'],after=current['assembly'],requests=identity),indent=2))
(g/'pencil-output.json.gz').write_bytes(gzip.compress(json.dumps(saved).encode(),mtime=0))
print('cases',len(measurements),'points',sum(r[2] for r in measurements),'identical',sum(r[-1]==0 for r in measurements))

import json,hashlib,math,csv
from pathlib import Path
g=Path(__file__).resolve().parent
def read(p):return json.loads((g/p).read_bytes())
def run(name):return {r['name']:r for r in read(name+'.json')['results']}
before,after=run('before'),run('after')
rows=[]
for c in read('inputs.json'):
    key=f"{c['id']}-{c['mode']}"
    filename=f'obj/{key}.json'
    assert hashlib.sha256((g/filename).read_bytes()).hexdigest()==c['native']
    actual=after[key]
    assert actual['interaction']=='paraxial_lens' and actual['mode']==c['mode']
    assert 'error' not in actual and actual['sameAfterReopen'] and actual['restoredMode']==c['mode']
    p=c['policy']
    native=read(filename)['dataSeries']
    assert len(native)==len(actual['fans'])==2
    for k,fan in enumerate(native):
        y=[v[0] for v in fan['y']]
        assert len(y)==41
        def calc(test):
            if 'error' in test:return dict(status='Unavailable',maxAbs=None,nrmse=None)
            f=test['fans'][k]
            assert len(f['y'])==len(f['x'])==len(y)
            assert max(abs(x-u) for x,u in zip(f['x'],fan['x']))<1e-14
            e=[abs(a-b) for a,b in zip(f['y'],y)]
            assert all(math.isfinite(d) for d in e)
            point=all(d<=p['absolute']+abs(b)*p['relative'] for d,b in zip(e,y))
            nrmse=math.sqrt(sum(d*d for d in e)/len(e))/max(p['absolute'],max(map(abs,y)))
            return dict(status=('Pass' if point or nrmse<=p['nrmse'] else 'Close' if nrmse<=p['closeNrmse'] else 'Difference'),maxAbs=max(e),nrmse=nrmse,pointwise=point)
        a,b=calc(before[key]),calc(actual)
        drift=max(abs(v-w) for v,w in zip(before[key]['fans'][k]['y'],actual['fans'][k]['y'])) if 'fans' in before[key] else None
        print(key,k,a['status'],b['status'],b['maxAbs'],drift)
        rows.append([c['id'],c['mode'],['T','S'][k],len(y),a['status'],a['maxAbs'],a['nrmse'],b['status'],b['maxAbs'],b['nrmse'],b['pointwise'],drift])
        if c['mode']!=1:assert b['status']=='Pass'
with (g/'errors.csv').open('w',newline='') as f:
    csv.writer(f).writerows([['row','mode','fan','count','before','beforeMax','beforeNrmse','after','afterMax','afterNrmse','afterPointwise','maxChange'],*rows])

def plane(tag):
    with (g/f'{tag}-plane.csv').open(encoding='utf-8-sig') as f:
        return list(csv.DictReader(f))
bp,ap=plane('before'),plane('after')
assert len(bp)==len(ap)==492
assert all((a['name'],a['node'],a['fan'],a['wave'],a['plane'])==(b['name'],b['node'],b['fan'],b['wave'],b['plane']) for a,b in zip(ap,bp))
assert all(abs(float(a['error']))<=1e-12 and abs(float(a['directionDelta']))<=1e-14 for a in ap)
mae=[]
for c in read('inputs.json'):
    if c['mode']!=1: continue
    key=f"{c['id']}-1"
    def mean(seq):return sum(seq)/len(seq)
    def metrics(rec,plane):
        ref=read(f'obj/{key}.json')['dataSeries']
        err=[abs(v-p[0]) for f,t in zip(rec[key]['fans'],ref) for v,p in zip(f['y'],t['y'])]
        op=[abs(float(r['error'])) for r in plane if r['name']==key]
        assert len(err)==len(op)==82
        return [mean(err),max(err),mean(op),max(op)]
    bm,am=metrics(before,bp),metrics(after,ap)
    assert am[2]<bm[2] and am[3]<bm[3]
    mae.append([key,*bm,*am,am[0]-bm[0]])
with (g/'mode1.csv').open('w',newline='') as f:
    csv.writer(f).writerows([['case','beforeMaeWaves','beforeMaxWaves','beforePlaneMaeMm','beforePlaneMaxMm','afterMaeWaves','afterMaxWaves','afterPlaneMaeMm','afterPlaneMaxMm','maeDeltaWaves'],*mae])

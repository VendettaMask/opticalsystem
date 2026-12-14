"""Compare every boundary, including interior crossings. Keep diagnostic failures."""
from pathlib import Path
from math import dist
import argparse
import json

root = Path(__file__).resolve().parent
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--after', type=Path, default=root/'after.json')
parser.add_argument('--score', type=Path, default=root/'score.json')
args = parser.parse_args()
def read(name): return json.loads((root/(name+'.json')).read_bytes())
native = read('native')
assert len(native)==13
rows = {}
for label in ('before','after'):
    computed=read(label) if label=='before' else json.loads(args.after.read_bytes())
    assert set(computed)==set(native)
    rows[label]={}
    for name,reference in native.items():
        assert reference['success'] and reference['dead']==0
        rays=reference['records'][1:]
        batch=computed[name]
        segments=batch['segments']
        matching=[(s['id'],s['face']) for s in segments]==[(q['object'],q['face']) for q in rays]
        stats=dict(matched=matching,detected=batch['termination']=='DetectorHit',
                   nativeObjects=[r['object'] for r in rays],productObjects=[r['id'] for r in segments],
                   detectorPlaneErrorMm=dist(segments[-1]['end'],rays[-1]['position']) if batch['termination']=='DetectorHit' else None)
        if matching:
            e=[0.,0.,0.,0.]
            opl=0.
            for i,(seg,ref) in enumerate(zip(segments,rays)):
                opl+=ref['distance']*ref['n']
                e[0]=max(e[0],dist(seg['end'],ref['position']))
                if i+1<len(rays): e[1]=max(e[1],dist(seg['outgoing'],rays[i+1]['direction']))
                e[2]=max(e[2],abs(seg['opl']-opl))
                e[3]=max(e[3],abs(seg['watts']-ref['watts']))
            stats.update(positionMm=e[0],direction=e[1],oplMm=e[2],watts=e[3],
                         passed=e[0]<=1e-7 and e[1]<=1e-9 and e[2]<=1e-7 and e[3]<=1e-12)
        else: stats.update(passed=False)
        rows[label][name]=stats
    print(label, {k:sum(int(v[k]) for v in rows[label].values()) for k in ('matched','detected','passed')})
args.score.write_text(json.dumps(rows,indent=2)+'\n',encoding='utf-8')
for key, row in rows['after'].items():
    print(key,*[f'{row.get(k,999):.7g}' for k in ['positionMm','direction','oplMm','watts']],row['passed'])
assert all(v['matched'] and v['detected'] for v in rows['after'].values())
if not all(v['passed'] for v in rows['after'].values()):raise SystemExit(1)

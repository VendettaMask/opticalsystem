from pathlib import Path
import json,math
out=Path(__file__).resolve().parent
native=json.loads((out/'native.json').read_text(encoding='utf8'))
info,*local=[json.loads(row) for row in (out/'check.jsonl').read_text(encoding='utf-8-sig').splitlines()]
assert native['closed'] and native['count']==5 and info['CanApply'] and info['SourceSha256']==native['sha']
assert len(local)==len(native['columns'])==10
rows=[]
for a,b in zip(local,native['columns']):
    assert a['label']==b['objects'][0]['name'] and a['expression']==b['objects'][2]['name'].upper()
    assert a['z']==b['objects'][1]['xyz'][2] and a['configuration']==b['configuration']
    assert len(b['rays'])==6
    errors=[]
    for ray in b['rays']:
        actual=[t for t in a['records'] if t['x']==ray['x'] and t['direction']==ray['n']]
        expected=[t for t in ray['hits'] if t['hitObj']==3]
        assert len(actual)==len(expected)>0
        opl=0
        for x,y in zip(actual,expected):
            opl+=y['pathLength']*y['index']
            # Sphere parents have one analytical face. Product stores parent ordinal * 1,000,000 + face 1.
            assert x['face'] % 1_000_000 == 1
            errors.append((math.dist(x['p'],[y[k] for k in 'xyz']),math.dist(x['k'],[y[k] for k in 'lmn']),abs(x['opl']-opl),x['face']//1_000_000!=y['hitFace']))
    p,k,opl,bad=zip(*errors)
    rows.append(dict(z=a['z'],column=a['configuration'],expr=a['expression'],rays=len(b['rays']),hits=len(p),positionMm=max(p),direction=max(k),oplMm=max(opl),faceMismatches=sum(bad)))
(out/'comparison.json').write_text(json.dumps(rows,indent=2),encoding='utf8')
print(len(rows),sum(r['hits'] for r in rows))
for key in ['positionMm','direction','oplMm','faceMismatches']:print(key,max(r[key] for r in rows))

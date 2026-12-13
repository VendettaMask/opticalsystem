"""Compare every launch and every finite hit, including misses and repeated crossings."""
from pathlib import Path
from collections import Counter
import json, math
out=Path(__file__).resolve().parent
native=json.loads((out/'native.json').read_text('utf-8'))
local=json.loads((out/'local.json').read_text('utf-8'))
assert native['closed'] and native['copySha'].upper()==native['sha'] and len(native['sets'])==len(local)
def vec(p,names):
    return [p[k] for k in names]
report=[]
for state,model in zip(native['sets'],local):
    assert model['name']==state['name'] and len(model['traces'])==len(state['rays'])
    stats=dict(name=state['name'],launches=len(state['rays']),sweepFacets=model['meshes'][1]['faces'],
               hits=0,faces=Counter(),failures=[],maxima={},rawParentRimRemaps=0,rawParentRearReversals=0)
    for i,(launch,ours) in enumerate(zip(state['rays'],model['traces'])):
        native_hits=launch['hits'][1:]
        assert native_hits[-1]['hitObj']==0 and all('RayError' not in entry['status'] for entry in native_hits)
        if len(native_hits)-1!=len(ours):
            stats['failures'].append([i,'hit count',len(native_hits)-1,len(ours)])
            continue
        path=opl=0.
        for j,(n,h) in enumerate(zip(native_hits[:-1],ours)):
            stats['hits']+=1
            stats['faces'][f"{n['hitObj']}/{n['hitFace']}"]+=1
            # SLEN collapses its rim into native face 0. Core reserves 3 for
            # the mechanical rim. SWEE is compared directly for every face.
            face = 0 if h['obj']==1 and h['face']==3 else h['face']
            stats['rawParentRimRemaps']+=int(face!=h['face'])
            if n['hitObj']!=h['obj'] or n['hitFace']!=face:
                stats['failures'].append([i,j,'id',n['hitObj'],n['hitFace'],h['obj'],h['face']])
            outgoing=native_hits[j+1]
            path+=n['pathLength']
            opl+=n['index']*n['pathLength']
            normal=vec(n,['xNorm','yNorm','zNorm'])
            # SLEN uses the same axial convention for both curved faces.
            # Core reports outward normals. SWEE normals require no sign change.
            if n['hitObj']==1 and n['hitFace']==2:
                normal=[-x for x in normal]
                stats['rawParentRearReversals']+=1
            for key,delta in dict(xyz=math.dist(h['p'],vec(n,'xyz')),
                                  direction=math.dist(h['k'],vec(outgoing,'lmn')),
                                  normal=math.dist(h['normal'],normal),
                                  path=abs(path-h['path']),opl=abs(opl-h['opl']),
                                  power=abs(outgoing['intensity']-h['power'])).items():
                assert math.isfinite(delta)
                if key not in stats['maxima'] or delta>stats['maxima'][key]['value']:
                    stats['maxima'][key]=dict(value=delta,ray=i,hit=j)
    print(stats['name'],stats['hits'],stats['faces'],len(stats['failures']),stats['failures'][:6],stats['maxima'])
    report.append(stats)
(out/'comparison.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf-8')
assert all(not line['failures'] for line in report)

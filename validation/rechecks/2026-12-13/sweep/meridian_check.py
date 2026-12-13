"""A full ring is continuous through the positive Y meridian."""
from pathlib import Path
import json, math
out=Path(__file__).resolve().parent
control=json.loads((out/'meridian.json').read_text(encoding='utf-8'))
full=json.loads((out/'native.json').read_text(encoding='utf-8'))['sets'][2]
ours=json.loads((out/'local.json').read_text(encoding='utf-8'))[2]
assert control['closed'] and full['angle']==360 and full['name']==ours['name']=='whole'
def normal(p,front):
    x,y,z=p
    y-=full['radius']-20
    rho=math.hypot(x,y)
    u=(rho-full['radius'])/2
    return [u*x/rho,u*y/rho,(-1 if front else 1)*math.sqrt(1-u*u)]
errors=[]
for trace in ours['traces']:
    for hit in trace:
        if hit['obj']==2 and hit['face'] in [1,3]:
            errors.append(math.dist(normal(hit['p'],hit['face']==1),hit['normal']))
cases=[]
for launch in control['sets'][0]['rays']:
    n=launch['hits'][1]
    assert n['hitObj']==2 and n['hitFace']==1
    x,y,z=[n[i] for i in 'xyz']
    expected=normal((x,y,z),True)
    cases.append(dict(x=x,z=z,nx=n['xNorm'],analytic_nx=expected[0],
                      xyz_error=abs(z-2*(1+expected[2])),
                      normal_error=math.dist(expected,[n[f'{i}Norm'] for i in 'xyz'])))
result=dict(analytic_checks=len(errors),max_core_error=max(errors),native_controls=cases,
            max_z_error=max(c['xyz_error'] for c in cases))
(out/'meridian-check.json').write_text(json.dumps(result,indent=2),encoding='utf-8')
print(result['max_core_error'],result['max_z_error'])

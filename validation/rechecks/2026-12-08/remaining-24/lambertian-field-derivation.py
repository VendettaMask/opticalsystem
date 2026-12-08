"""Compare coherency matrices; a common propagation phase is unobservable here."""
import json,sys
from pathlib import Path
import numpy as np
root=Path(sys.argv[1]);data=json.loads((root/'native-lambertian-polarization/native-lambertian-polarization.json').read_text());out=[]
def k(v):return np.array([v['l'],v['m'],v['n']])
def e(v):return np.array([complex(v['e'+c+'r'],v['e'+c+'i']) for c in 'xyz'])
def rho(v):
    a=e(v);return np.outer(a,a.conj())/(a.conj()@a).real
for row in data:
    for ray,r in enumerate(row['rays']):
        segments=r['segments']
        for j,diff in enumerate(segments):
            if 'ScatteredFrom' not in diff['status']:continue
            spec=next((s for s in segments[:j] if s['segmentParent']==diff['segmentParent'] and s['segmentLevel']==diff['segmentLevel'] and 'ScatteredFrom' not in s['status']),None)
            if spec is None:continue
            a=k(spec);b=k(diff);cross=np.cross(a,b);x,y,z=cross;K=np.array([[0,-z,y],[z,0,-x],[-y,x,0]])
            R=np.eye(3)+K+K@K/(1+a@b)
            error=float(np.max(np.abs(R@rho(spec)@R.T-rho(diff))))
            out.append(dict(shape=row['shape'],ray=ray,parent=diff['segmentParent'],minimalRotationMaximumCoherencyError=error))
(root/'lambertian-field-derivation.json').write_text(json.dumps(out,indent=2));print(json.dumps(out,indent=2))

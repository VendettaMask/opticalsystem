"""Independent ray/triangle calculation tests the detector's physical facets."""
import json,math,sys
from pathlib import Path
import numpy as np
root=Path(sys.argv[1]); source=sys.argv[2] if len(sys.argv)>2 else 'native-polar-controls-corrected'
rows=json.loads((root/source/'native-polar.json').read_text())[:5]
radius=rows[0].get('radius',10); maximum=math.radians(rows[0].get('maximum',180))
def pt(t,p): return radius*np.array([math.sin(t)*math.cos(p),math.sin(t)*math.sin(p),math.cos(t)])
def hit(o,d,a,b,c):
    e=b-a; f=c-a; h=np.cross(d,f); den=e@h
    if abs(den)<1e-14:return float('inf')
    s=o-a; u=s@h/den; q=np.cross(s,e); v=d@q/den; t=f@q/den
    return t if t>0 and u>=-1e-12 and v>=-1e-12 and u+v<=1+1e-12 else float('inf')
report=[]
for nr,np_,diag in ((25,48,0),(25,48,1),(13,48,0)):
    faces=[]
    for j in range(np_):
        for i in range(nr-1):
            a=pt(i*maximum/(nr-1),j*2*math.pi/np_); b=pt((i+1)*maximum/(nr-1),j*2*math.pi/np_)
            c=pt((i+1)*maximum/(nr-1),(j+1)*2*math.pi/np_); d=pt(i*maximum/(nr-1),(j+1)*2*math.pi/np_)
            faces.extend(((a,b,c),(a,c,d)) if diag==0 else ((a,b,d),(b,c,d)))
    errors=[]
    for r in rows:
        o=np.array(r['origin']); d=np.array(r['direction']); t=min(hit(o,d,*f) for f in faces)
        n=r['rays'][0]['segments'][-1]; expected=np.array([n['x'],n['y'],n['z']])
        errors.append(dict(theta=r['theta'],phi=r['phi'],distance=t,maxPositionError=float(np.max(np.abs(o+t*d-expected)))))
    report.append(dict(radial=nr,azimuth=np_,diagonal=diag,errors=errors))
(root/('polar-facet-'+source+'.json')).write_text(json.dumps(report,indent=2)); print(json.dumps(report,indent=2))

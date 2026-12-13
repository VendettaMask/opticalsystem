"""Independent reconstruction of active ring placements. Check strict interior overlap and exact tangent witnesses."""
from pathlib import Path
from itertools import combinations
from math import sin,cos,radians,sqrt,floor
import numpy as np
import json
here=Path(__file__).resolve().parent
examples=here.parents[4]/"src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Geometry Creation"
out=[]
for name in ["Ring Array Example 1-*","Ring Array Example 3-*"]:
    path=next(examples.glob(name+".ZMX"))
    objects=[]
    raw=path.read_bytes()
    lines=raw.decode("utf16" if raw[:2]==b'\xff\xfe' else 'utf8').splitlines()
    for line in lines:
        tokens=line.strip().split()
        if not tokens:continue
        if tokens[0]=='NSOH':objects.append(dict(kind=tokens[1],p=[None]))
        if tokens[0]=='NSOP':objects[-1]['offsets']=list(map(float,tokens[1:7]))
        if tokens[0]=='NSOD':
            assert len(objects[-1]['p'])==int(tokens[1])
            objects[-1]['p'].append(float(tokens[2]))
    assert objects[1]['p'][1:]==[3,0,1,1,1,-3,0,1,1]
    frames=[]
    for num,o in enumerate(objects,1):
        if o['kind']!='NSC_ARRR':continue
        _,parent,mode,n,radius,alpha,beta,gamma,delta,epsilon=o['p']
        assert parent==2 and o['offsets'][:5]==[0]*5
        for i in range(int(n)):
            t=radians(gamma+i*delta/n+o['offsets'][5])
            u=np.array([cos(t),sin(t),0]);z=np.array([0.,0.,1.])
            if mode==0:
                assert beta==0
                orig=u*(radius+floor((i*delta/n)/360)*epsilon);axis=z
            else:
                b=radians(beta)
                orig=u*radius*sin(b)+z*radius*(1-cos(b));axis=z*cos(b)-u*sin(b)
            frames.append((num,i+1,orig,axis))
    contacts=[];overlaps=[]
    for f,g in combinations(frames,2):
        point=(f[2]+g[2]+.5*(f[3]+g[3]))/2
        margins=[]
        for obj,instance,orig,norm in [f,g]:
            d=point-orig
            z=d.dot(norm);r=np.linalg.norm(d-z*norm)
            sag=3-sqrt(9-r*r) if r<3 else 3
            margins.append([1-r,z-sag,1-sag-z])
        witness=dict(pair=[f[:2],g[:2]],point=point.tolist(),marginsMm=margins)
        if min(map(min,margins))>1e-7: overlaps.append(witness)
        # Planar hexagon 6 equal sectors has exact chord length R at step 60 degrees.
        elif min(map(min,margins))>=-1e-13:contacts.append(witness)
    out.append(dict(original=path.name,instances=len(frames),strictOverlapWitnessCount=len(overlaps),
                    tangentWitnessCount=len(contacts),overlaps=overlaps,contacts=contacts))
    print(path.name,len(frames),len(overlaps),len(contacts))
(here/'ring-witness.json').write_text(json.dumps(out,indent=2),encoding='utf8')

"""Audit the emitted indexed mesh without consulting its flags or per-face metrics."""
from pathlib import Path
import json,hashlib,gzip,struct
from collections import Counter,defaultdict
import numpy as np
from decode import Data

base=Path(__file__).resolve().parent
g=json.loads((base/'geometry.json').read_text(encoding='utf8'))[0]
doc=json.loads((base/'core-original.json').read_text(encoding='utf8'))
reader=Data(base.parents[3]/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Objects/CAD Files'/g['file'])
raw=gzip.decompress((base/'display.gz').read_bytes())
assert hashlib.sha256(raw).hexdigest().upper()==doc['meshSha256']
assert raw[:8]==b'STARMESH'
ver,flags,n,m=struct.unpack_from('<HHii',raw,8)
assert (ver,flags)==(1,0)
points=np.frombuffer(raw,'<f8',offset=20,count=3*n).reshape(-1,3)
indices=np.frombuffer(raw,'<i4',offset=20+24*n).reshape(m,4)
assert np.isfinite(points).all()
assert min(indices[:,3])==1 and max(indices[:,3])==len(g['faces'])
assert set(indices[:,:3].flat)==set(range(n))
tri=points[indices[:,:3]]
a,b,c=tri.transpose(1,0,2)
normal=np.cross(b-a,c-a)
assert min(np.linalg.norm(normal,axis=1))>0
surface_area=np.linalg.norm(normal,axis=1).sum()/2
volume=np.sum(a*np.cross(b,c))/6
assert volume>0
edges=defaultdict(list)
for i,j,k,num in indices:
    for x,y in [(i,j),(j,k),(k,i)]:
        edges[tuple(sorted([int(x),int(y)]))].append((x<y,num))
assert all(len(v)==2 and v[0][0]!=v[1][0] for v in edges.values())
assert n-len(edges)+m==g['topology']['euler']
native_faces=defaultdict(list)
for f in g['faces']:
    for loop in f['loops']:
        for e in loop:native_faces[abs(e)].append(f['shellIndex']+1)
required_pairs={tuple(sorted(v))for v in native_faces.values()}
computed_pairs={tuple(sorted([int(face1),int(face2)])) for (_,face1),(_,face2) in edges.values() if face1!=face2}
assert computed_pairs==required_pairs
samples=tri.mean(axis=1)
faces=[]
for row in g['faces']:
    which=indices[:,3]==row['shellIndex']+1
    corners=points[np.unique(indices[which,:3])]
    assert which.any() and len(corners)>=3
    dev,_=reader.surface(row['surface'],corners)
    sag,_=reader.surface(row['surface'],samples[which])
    faces.append(dict(face=row['entity'],type=row['type'],triangles=int(which.sum()),vertices=len(corners),
                       maxVertexResidualMm=float(max(dev)),maxCentroidResidualMm=float(max(sag))))
d=dict(vertices=n,triangles=m,edges=len(edges),surfaceCount=len(faces),positiveVolumeMm3=volume,
       surfaceAreaMm2=surface_area,boundsMm=[list(points.min(axis=0)),list(points.max(axis=0))],
       distinctSourceAdjacentFacePairs=len(required_pairs),meshAdjacentFacePairs=len(computed_pairs),
       meshAdjacencyEqualsSource=True,edgeUsesExactlyTwoOpposite=True,
       maxVertexResidualMm=max(f['maxVertexResidualMm'] for f in faces),
       maxCentroidResidualMm=max(f['maxCentroidResidualMm'] for f in faces))
print(d)
(base/'display.json').write_text(json.dumps(dict(**d,faces=faces),indent=2),encoding='utf8')


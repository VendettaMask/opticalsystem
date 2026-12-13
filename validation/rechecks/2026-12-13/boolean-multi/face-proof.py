"""Determine physical face owners independently from the two sphere equations.
The direct hitFace vs. parent ordinal mismatch is also retained in comparison.json.
"""
from pathlib import Path
import json,math
out=Path(__file__).resolve().parent
def load(name):return json.loads((out/name).read_text(encoding='utf-8-sig'))
original,swapped=map(load,('native.json','native-swapped.json'))
assert original['closed'] and swapped['closed'] and original['sha']==swapped['sha'] and original['count']==swapped['count']==5
info,*local=[json.loads(line) for line in (out/'check.jsonl').read_text(encoding='utf-8-sig').splitlines()]
assert original['sha']==info['SourceSha256']
def owner(hit,sep):
    # These samples lie on exactly one analytic sphere, away from the shared seam.
    residual=[abs(hit['x']**2+(hit['y']-2.5)**2+(hit['z']-center)**2-1) for center in (0,sep)]
    assert min(residual)<1e-12 and max(residual)>.01
    return residual.index(min(residual))
def face_names(expr):
    assert len(expr)==3 and expr[1] in '+-&^$'
    names=expr[0]+expr[2]
    return names[::-1] if expr[1]=='$' else names
def columns(doc):return {(x['z'],x['objects'][2]['name'].upper()):x for x in doc['columns']}
primary,reverse=columns(original),columns(swapped)
assert len(primary)==len(reverse)==len(local)==10
summary=[]
for record in local:
    sep=record['z'];e=record['expression']
    swapped_expr='B'+{'-':'$','$':'-'}.get(e[1],e[1])+'A'
    a,b=primary[sep,e],reverse[sep,swapped_expr]
    assert b['objects'][2]['xyz']==[0.,2.5,sep]
    assert len(a['rays'])==len(b['rays'])==6
    details=[];normal_checks=[]
    for ra,rb in zip(a['rays'],b['rays']):
        assert (ra['x'],ra['n'])==(rb['x'],rb['n'])
        hits_a=[t for t in ra['hits'] if t['hitObj']==3]
        hits_b=[t for t in rb['hits'] if t['hitObj']==3]
        hits_c=[t for t in record['records'] if (t['x'],t['direction'])==(ra['x'],ra['n'])]
        assert len(hits_a)==len(hits_b)==len(hits_c)>0
        for x,y,z in zip(hits_a,hits_b,hits_c):
            i,j=owner(x,sep),owner(y,sep)
            assert i==j==z['face']//1_000_000 and z['face']%1_000_000==1
            assert face_names(e)[x['hitFace']]==face_names(swapped_expr)[y['hitFace']]=='AB'[i]
            # Zemax reports the original sphere's normal. The solver stores
            # the oriented boundary of the result solid, including cutouts.
            parent=[x['x'],x['y']-2.5,x['z']-i*sep]
            inside_other=x['x']**2+(x['y']-2.5)**2+(x['z']-(1-i)*sep)**2<1
            cut=(e[1]=='-' and i==1) or (e[1]=='$' and i==0) or (e[1]=='^' and inside_other)
            oriented=[-val if cut else val for val in parent]
            native_normal=[x[t] for t in ('xNorm','yNorm','zNorm')]
            normal_checks.append((math.dist(parent,native_normal),math.dist(oriented,z['normal']),math.dist(native_normal,z['normal']),cut))
            dist=lambda fields:math.dist([x[k] for k in fields],[y[k] for k in fields])
            details.append((dist('xyz'),dist('lmn'),dist(('xNorm','yNorm','zNorm')),x['hitFace']!=i,x['hitFace']!=y['hitFace']))
    d,k,n,p,q=zip(*details)
    parent,oriented,direct,flipped=zip(*normal_checks)
    summary.append(dict(z=sep,original=e,swapped=swapped_expr,hitCount=len(d),nativeFaceOrder=face_names(e),swappedFaceOrder=face_names(swapped_expr),
        positionMm=max(d),direction=max(k),normal=max(n),rawParentIndexDifferences=sum(p),nativeFaceRenumbered=sum(q),wrongPhysicalOwner=0,
        nativeVsParentNormal=max(parent),coreVsOrientedNormal=max(oriented),rawNormalDifference=max(direct),cutSurfaceNormals=sum(flipped)))
(out/'face-proof.json').write_text(json.dumps(summary,indent=2),encoding='utf8')
for k in ('hitCount','rawParentIndexDifferences','nativeFaceRenumbered','wrongPhysicalOwner','cutSurfaceNormals'):print(k,sum(r[k] for r in summary))
for k in ('positionMm','direction','normal','nativeVsParentNormal','coreVsOrientedNormal','rawNormalDifference'):print(k,max(r[k] for r in summary))

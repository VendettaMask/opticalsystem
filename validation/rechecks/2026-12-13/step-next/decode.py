"""Independent STEP AP203 audit. No tessellator or product parser involved."""
from collections import Counter,defaultdict
from pathlib import Path
import json, math, re, hashlib
import numpy as np
from scipy.interpolate import BSpline
from numpy.linalg import norm

here=Path(__file__).resolve().parent
resources=Path.home()/'Documents/Zemax/Objects/CAD Files'
def sha(file): return hashlib.sha256(file.read_bytes()).hexdigest()
def blocks(s):
    """Decode parameters, retaining entity references as #strings. STEP complex entities have multiple blocks."""
    stream=iter(re.findall(r"'(?:''|[^'])*'|#[0-9]+|\.[A-Z0-9_]+\.|[\+\-]?(?:[0-9]+\.[0-9]*|\.[0-9]+|[0-9]+)(?:E[\+\-]?[0-9]+)?|[A-Z_][A-Z0-9_]*|[()*$]",s))
    def parse():
        result=[]
        for x in stream:
            if x==')': return result
            if x=='(': result.append(parse())
            elif x[0].isalpha():
                assert next(stream)=='('
                result.append((x,parse()))
            elif x=='.T.' or x=='.F.': result.append(x=='.T.')
            elif x[0] in "'#.$*":result.append(x)
            else: result.append(float(x))
        return result
    result=parse()
    if isinstance(result[0],list): result=result[0]
    return dict(result)
def unit(a):return a/norm(a)
def sampled(fn,breaks,n=65):
    return np.vstack([fn(np.linspace(a,b,n)) for a,b in zip(breaks,breaks[1:])])
def expand(points,weights,degree,mults,knots):
    # Homogeneous B-spline evaluation with the original weights and knots.
    rows=np.column_stack([points,np.ones(len(points))])*np.array(weights)[:,None]
    curve=BSpline(np.repeat(knots,np.array(mults,dtype=int)),rows,int(degree))
    def fn(t):
        v=curve(t)
        return v[...,:3]/v[...,3:4]
    return fn
class Data:
    def __init__(self,p):
        self.p=p
        body=p.read_text(encoding='ascii').split('DATA;')[1].split('ENDSEC;')[0]
        self.e={k:blocks(v) for k,v in re.findall(r'(#\d+)\s*=\s*(.*?);',body,flags=re.S)}
        assert len(self.e)==body.count(';')
        unit,=self.keys('LENGTH_UNIT')
        assert self.e[unit]['SI_UNIT']==['.MILLI.','.METRE.']
        uncertainty,=self.keys('UNCERTAINTY_MEASURE_WITH_UNIT')
        self.epsilon=self.args(uncertainty)[0][1][0]
        rep,=self.keys('ADVANCED_BREP_SHAPE_REPRESENTATION')
        part,=[i for i in self.args(rep)[1] if 'MANIFOLD_SOLID_BREP' in self.e[i]]
        self.shell=self.args(part)[1]
        self.faces=self.e[self.shell]['CLOSED_SHELL'][1]
        assert set(self.faces)==set(self.keys('ADVANCED_FACE'))
        self.tmax=0.
        self.verts={i:self.pnt(self.args(i)[1]) for i in self.keys('VERTEX_POINT')}
        self.edges={i:self.decode_edge(i) for i in self.keys('EDGE_CURVE')}
    def kind(self,i):
        d=self.e[i]
        return next((k for k in d if k.startswith('RATIONAL_')),next(iter(d)))
    def keys(self,n):return [k for k,d in self.e.items() if n in d]
    def args(self,i):return self.e[i][self.kind(i)]
    def pnt(self,i):return np.array(self.args(i)[1])
    def frame(self,i):
        _,o,w,x=self.args(i)
        w=unit(self.pnt(w))
        v=unit(np.cross(w,self.pnt(x)))
        return self.pnt(o),np.stack([np.cross(v,w),v,w])
    def decode_edge(self,i):
        _,v1,v2,c,sense=self.args(i)
        p,q=self.verts[v1],self.verts[v2]
        kind=self.kind(c)
        a=self.args(c)
        if kind=='LINE':
            o=self.pnt(a[1]);v=unit(self.pnt(self.args(a[2])[1]))
            samples=np.array([o+np.dot(v,z-o)*v for z in [p,q]])
            assert np.dot(q-p,v)*(1 if sense else -1)>0
        elif kind=='CIRCLE':
            o,b=self.frame(a[1]);r=a[2]
            m,n=(math.atan2(y,x) for x,y,_ in (np.array([p,q])-o)@b.T)
            angle=(n-m)%(2*np.pi) if sense else -((m-n)%(2*np.pi))
            if v1==v2: angle=2*np.pi*(1 if sense else -1)
            t=np.linspace(m,m+angle,129)
            samples=o+r*(np.cos(t)[:,None]*b[0]+np.sin(t)[:,None]*b[1])
        else:
            if kind=='RATIONAL_B_SPLINE_CURVE':
                degree,ids,*_=self.e[c]['B_SPLINE_CURVE']
                mults,knots,_=self.e[c]['B_SPLINE_CURVE_WITH_KNOTS']
                w=a[0]
            else:
                assert kind=='B_SPLINE_CURVE_WITH_KNOTS'
                _,degree,ids,_,_,_,mults,knots,_=a
                w=[1.]*len(ids)
            f=expand([self.pnt(j) for j in ids],w,degree,mults,knots)
            samples=sampled(f,knots)
            if not sense:samples=samples[::-1]
        self.tmax=max(self.tmax,norm(samples[0]-p),norm(samples[-1]-q))
        return samples
    def surface(self,i,samples):
        typ=self.kind(i)
        face=self.args(i)
        if typ=='RATIONAL_B_SPLINE_SURFACE':
            du,dv,grid,*_=self.e[i]['B_SPLINE_SURFACE']
            mu,mv,ku,kv,_=self.e[i]['B_SPLINE_SURFACE_WITH_KNOTS']
            w=np.array(face[0])
            pts=np.array([[self.pnt(k) for k in row] for row in grid])
            v=pts[1,0]-pts[0,0]
            assert du==1 and max(norm((pts[1]-pts[0])-v,axis=1))<1e-12 and np.array_equal(w[0],w[1])
            assert max(abs((pts[0]-pts[0,0])@unit(v)))<1e-12
            f=expand(pts[0],w[0],dv,mv,kv)
            t=(samples-pts[0,0])@v/(v@v)
            target=samples-t[:,None]*v
            # Project to the exact ruled rational profile. Dense start then Gauss-Newton minimization.
            a=np.concatenate([np.linspace(l,r,129) for l,r in zip(kv,kv[1:])])
            init=a[np.argmin(norm(target[:,None]-f(a),axis=2),axis=1)]
            for _ in range(9):
                step=(kv[-1]-kv[0])*1e-7
                tangent=(f(init+step)-f(init-step))/(2*step)
                delta=np.sum((target-f(init))*tangent,axis=1)/np.sum(tangent**2,axis=1)
                init=np.clip(init+delta,kv[0],kv[-1])
            err=norm(f(init)+np.clip(t,0,1)[:,None]*v-samples,axis=1)
            return err,dict(extrusion=v.tolist(),spanCount=len(kv)-1,degreeV=int(dv),
                uExtent=[min(t),max(t)],vExtent=[min(init),max(init)])
        o,b=self.frame(face[1])
        xyz=(samples-o)@b.T
        x,y,z=xyz.T
        rho=np.hypot(x,y)
        if typ=='PLANE':return abs(z),{}
        extra=dict(radius=face[2],radians=float(np.ptp(np.unwrap(np.arctan2(y,x)))))
        if typ=='CYLINDRICAL_SURFACE':return abs(rho-face[2]),extra
        if typ=='CONICAL_SURFACE':return abs((rho-face[2])*math.cos(face[3])-z*math.sin(face[3])),extra
        assert typ=='TOROIDAL_SURFACE'
        return abs(np.hypot(rho-face[2],z)-face[3]),extra
    def inspect(self):
        uses=defaultdict(list)
        result=[]
        holes=0
        for idx,key in enumerate(self.faces):
            _,bounds,s,same=self.args(key)
            loops=[]
            for bound in bounds:
                _,loop,outer=self.args(bound)
                eo=self.args(loop)[1]
                if self.kind(bound)=='FACE_BOUND':holes+=1
                edges=[]
                directions=[]
                for edge in eo[::1 if outer else -1]:
                    _,_,_,ec,forward=self.args(edge)
                    if not outer:forward=not forward
                    _,a,b,c,aligned=self.args(ec)
                    uses[ec].append((forward,key))
                    edges.append((a,b) if forward else (b,a))
                    directions.append(int(ec[1:])*(1 if forward else -1))
                assert all(edges[j][1]==edges[(j+1)%len(edges)][0] for j in range(len(edges))),key
                loops.append(directions)
            pts=np.vstack([self.edges['#'+str(abs(x))][::1 if x>0 else -1] for loop in loops for x in loop])
            err,details=self.surface(s,pts)
            result.append(dict(shellIndex=idx,entity=key,surface=s,type=self.kind(s),sameSense=same,loops=loops,
                samples=len(pts),maxDeviationMm=max(err),bboxEdgesMm=[pts.min(axis=0).tolist(),pts.max(axis=0).tolist()],**details))
        assert set(uses)==set(self.edges)
        assert all(len(v)==2 and v[0][0]!=v[1][0] for v in uses.values())
        adj=defaultdict(set)
        for (_,a),(_,b) in uses.values():adj[a].add(b);adj[b].add(a)
        visited=set()
        todo=[self.faces[0]]
        while todo:
            i=todo.pop()
            if i in visited:continue
            visited.add(i);todo.extend(adj[i]-visited)
        assert visited==set(self.faces)
        pts=np.vstack(list(self.edges.values()))
        chi=len(self.verts)-len(self.edges)+len(self.faces)-holes
        d=dict(file=self.p.name,sha256=sha(self.p),uncertaintyMm=self.epsilon,topology=dict(faces=len(self.faces),loops=len(self.keys('EDGE_LOOP')),
          holes=holes,edges=len(self.edges),vertices=len(self.verts),orientedEdges=sum(map(len,uses.values())),euler=chi,
          genus=(2-chi)//2,pairedOpposite=True,closedLoops=True,connected=True),
          surfaces=Counter(r['type'] for r in result),curves=Counter(self.kind(self.args(i)[3]) for i in self.edges),
          bboxEdgesMm=[pts.min(axis=0).tolist(),pts.max(axis=0).tolist()],maxEndpointDeviationMm=self.tmax,
          samples=sum(f['samples'] for f in result),maxSurfaceDeviationMm=max(r['maxDeviationMm'] for r in result))
        sidecar=Path(str(self.p)+'.ZMN')
        rows=[[int(x) for x in l.split()] for l in sidecar.read_text(encoding='utf16').splitlines()]
        assert rows[0]==[1,len(result)] and [r[0] for r in rows[1:]]==list(range(len(result)))
        d['zmn']=dict(sha256=sha(sidecar),format=rows[0][0],surfaceToFace=[r[1] for r in rows[1:]])
        d['originalFacesOutsideUncertainty']=[r['entity'] for r in result if r['maxDeviationMm']>self.epsilon]
        d['withinDeclaredUncertainty']=bool(max(d['maxSurfaceDeviationMm'],d['maxEndpointDeviationMm'])<=self.epsilon)
        print({k:v for k,v in d.items() if k!='zmn'})
        print('worst',[(r['entity'],r['type'],r['maxDeviationMm'])for r in sorted(result,key=lambda x:-x['maxDeviationMm'])[:5]])
        return dict(**d,faces=result)

if __name__=='__main__':
    cases=json.loads((here/'native.json').read_text(encoding='utf8'))['cases']
    filenames={x['original']['row']['Comment'] for x in cases.values()}
    summaries=[]
    for filename in filenames:
        parsed=Data(resources/filename).inspect()
        for x in cases.values():
            if x['original']['row']['Comment']!=filename:continue
            assert parsed['sha256']==x['hashes'][filename]
            assert parsed['topology']['faces']==x['original']['cad']['NumberOfSurfaces']
            assert x['original']['typesettings']['RaysIgnoreObject']=='Always'
            assert x['control']['typesettings']['RaysIgnoreObject']=='Never'
            assert not x['original']['draw']['DoNotDrawObject']
        summaries.append(parsed)
    (here/'geometry.json').write_text(json.dumps(summaries,indent=2),encoding='utf8')
    if any(max(p['maxSurfaceDeviationMm'],p['maxEndpointDeviationMm'])>p['uncertaintyMm'] for p in summaries):
        raise SystemExit('Raw STEP boundary deviation exceeds declared uncertainty. See geometry.json for the failed faces.')


"""Generate analytic AP203 controls independent of the C# importer. All lengths are mm."""
from pathlib import Path
from math import dist
root=Path(__file__).resolve().parent
repo=root.parents[3]
cases=repo/'tests/OpticalSystemDesign.Tests/Fixtures/StepOptics'
box=[(-2,-2),(2,-2),(2,2),(-2,2)]
bore=[(-1,-1),(-1,1),(1,1),(1,-1)]
notch=[(-2,-2),(2,-2),(2,0),(0,0),(0,2),(-2,2)]
def model(rings,flip=False):
    lines=[]; edges={}; corners={}; points={}
    def add(entity):
        key='#'+str(len(lines)+1)
        lines.append(key+' = '+entity+';')
        return key
    def coords(v):return ','.join(str(float(x)) for x in v)
    def direction(v):return add(f"DIRECTION('',({coords(v)}))")
    def point(pt):
        if pt not in points:
            points[pt]=add(f"CARTESIAN_POINT('',({coords(pt)}))")
            corners[pt]=add(f"VERTEX_POINT('',{points[pt]})")
        return points[pt]
    def edge(u,v):
        if (v,u) in edges:
            ref,flag=edges[(v,u)],'.F.'
        else:
            p=point(u);point(v)
            l=dist(u,v)
            d=direction([(b-a)/l for a,b in zip(u,v)])
            vector=add(f"VECTOR('',{d},{float(l)})")
            line=add(f"LINE('',{p},{vector})")
            ref=add(f"EDGE_CURVE('',{corners[u]},{corners[v]},{line},.T.)")
            edges[u,v]=ref
            flag='.T.'
        return add(f"ORIENTED_EDGE('',*,*,{ref},{flag})")
    def face(loops,n,x):
        axis=add(f"AXIS2_PLACEMENT_3D('',{point(loops[0][0])},{direction(n)},{direction(x)})")
        plane=add(f"PLANE('',{axis})")
        bounds=[]
        for i,loop in enumerate(loops):
            if flip:loop=list(reversed(loop))
            ring=','.join(edge(a,b) for a,b in zip(loop,loop[1:]+loop[:1]))
            path=add(f"EDGE_LOOP('',({ring}))")
            kind='FACE_OUTER_BOUND' if not i else 'FACE_BOUND'
            bounds.append(add(f"{kind}('',{path},{'.F.' if flip else '.T.'})"))
        return add(f"ADVANCED_FACE('',({','.join(bounds)}),{plane},.T.)")
    faces=[]
    for z in [0,2]:
        faces.append(face([[(x,y,z) for x,y in (r if z else reversed(r))] for r in rings],(0,0,1 if z else -1),(1,0,0)))
    for ring in rings:
        for (x,y),(u,v) in zip(ring,ring[1:]+ring[:1]):
            loop=[(x,y,0),(u,v,0),(u,v,2),(x,y,2)]
            faces.append(face([loop],(v-y,x-u,0),(0,0,1)))
    shell=add(f"CLOSED_SHELL('',({','.join(faces)}))")
    solid=add(f"MANIFOLD_SOLID_BREP('',{shell})")
    mm=add('(LENGTH_UNIT() NAMED_UNIT(*) SI_UNIT(.MILLI.,.METRE.))')
    rad=add('(NAMED_UNIT(*) PLANE_ANGLE_UNIT() SI_UNIT($,.RADIAN.))')
    sr=add('(NAMED_UNIT(*) SI_UNIT($,.STERADIAN.) SOLID_ANGLE_UNIT())')
    unc=add(f"UNCERTAINTY_MEASURE_WITH_UNIT(LENGTH_MEASURE(1.E-7),{mm},'distance_accuracy_value','')")
    ctx=add(f"(GEOMETRIC_REPRESENTATION_CONTEXT(3) GLOBAL_UNCERTAINTY_ASSIGNED_CONTEXT(({unc})) GLOBAL_UNIT_ASSIGNED_CONTEXT(({mm},{rad},{sr})) REPRESENTATION_CONTEXT('','3D'))")
    rep=add(f"ADVANCED_BREP_SHAPE_REPRESENTATION('Analytic',({solid}),{ctx})")
    app=add("APPLICATION_CONTEXT('configuration controlled 3d designs of mechanical parts and assemblies')")
    add(f"APPLICATION_PROTOCOL_DEFINITION('international standard','config_control_design',1994,{app})")
    mech=add(f"MECHANICAL_CONTEXT('',{app},'mechanical')")
    product=add(f"PRODUCT('Analytic','Analytic','',({mech}))")
    form=add(f"PRODUCT_DEFINITION_FORMATION_WITH_SPECIFIED_SOURCE('1','',{product},.NOT_KNOWN.)")
    design=add(f"DESIGN_CONTEXT('',{app},'design')")
    pd=add(f"PRODUCT_DEFINITION('1','',{form},{design})")
    shape=add(f"PRODUCT_DEFINITION_SHAPE('','',{pd})")
    add(f"SHAPE_DEFINITION_REPRESENTATION({shape},{rep})")
    return """ISO-10303-21;
HEADER;
FILE_DESCRIPTION(('STEP AP203'),'1');
FILE_NAME('Analytic.step','2026-12-13T00:00:00',('STEP regression'),('OSD'),'AP203','AP203','');
FILE_SCHEMA(('CONFIG_CONTROL_DESIGN'));
ENDSEC;
DATA;
"""+'\n'.join(lines)+'\nENDSEC;\nEND-ISO-10303-21;\n'
if __name__=='__main__':
    cases.mkdir(parents=True,exist_ok=True)
    for name,shape in [('Box',model([box])),('Reverse',model([box],True)),('Through',model([box,bore])),('Reentrant',model([notch]))]:
        (cases/(name+'.step')).write_text(shape,encoding='ascii',newline='\n')

"""Independent Cartesian interval reconstruction of the 5+20 fixed controls, no phase fitting.
Run python -B proof.py in this folder. Inputs are the original ZMX, PMMA entry, declared
test directions, recorded default powers and unmodified native reference values.
"""
import csv, json, math, hashlib, sys
from fractions import Fraction
from pathlib import Path
from mpmath import iv,mp
repeat=sys.argv[1:]==["--repeat"]
iv.dps=108 if repeat else 72
mp.dps=iv.dps+8
D=iv.mpf
eps=D("1e-12")
here=Path(__file__).resolve().parent
report=here.parent/"led"
root=here.parents[3]
inputs={}
def read(path):
    b=path.read_bytes()
    inputs[path.relative_to(root).as_posix()]=hashlib.sha256(b).hexdigest()
    return b
def js(path):return json.loads(read(path))
def dot(u,v):return sum(a*b for a,b in zip(u,v,strict=True))
def cross(u,v):return tuple(u[i]*v[j]-u[j]*v[i] for i,j in [(1,2),(2,0),(0,1)])
def advance(p,k,t):return tuple(a+b*t for a,b in zip(p,k,strict=True))
def unit(u):
    l=iv.sqrt(dot(u,u))
    return tuple(a/l for a in u)
def norm2(e):return sum(abs(a)**2 for a in e)
def field(k):
    # Reference X projected onto the plane normal to k, second axis k cross X.
    y=unit(cross(k,(1,0,0)))
    x=cross(y,k)
    b=iv.mpc(1,1)*D('.8')/iv.sqrt(2)
    return tuple(D('.6')*xi+b*yi for xi,yi in zip(x,y))
def ball(p,k,z,r):
    u=(p[0],p[1],p[2]-z)
    h=dot(k,u)
    t=iv.sqrt(h*h+r*r-dot(u,u))-h
    n=unit(advance(u,k,t))
    assert t>0
    return advance(p,k,t),n,t
def transmitted(n,c,sw,pw):
    # Power flux across the interface, written as squared electric transmission
    # coefficients multiplied by the outgoing-to-incoming normal admittance.
    q=iv.sqrt(1-n*n*(1-c*c))
    num=4*n*c*q
    return sw*num/(n*c+q)**2+pw*num/(c+n*q)**2
def led(angle,az,initial=None):
    t=angle*iv.pi/180
    u=az*iv.pi/180
    k=(iv.sin(t)*iv.cos(u),iv.sin(t)*iv.sin(u),iv.cos(t))
    p=(D(0),D(0),emitter['z'])
    if initial is not None:
        p=tuple(D(initial[x])for x in 'xyz')
        k=unit(tuple(D(initial[x])for x in 'lmn'))
    e=field(k)
    flux=[norm2(e)]
    geometry=[]
    if k[2]<0:
        p,n,t=ball(p,k,die['z']+die[5]+die[6],die[6])
        assert iv.sqrt(p[0]*p[0]+p[1]*p[1])<die[8]
        geometry.append((p,t))
        c=dot(k,n)
        assert c>0
        s=unit(cross(k,n))
        m2=iv.mpc('.7','7')**2
        q2=m2-index**2*(1-c*c)
        q=iv.mpc(iv.sqrt((abs(q2)+q2.real)/2),iv.sqrt((abs(q2)-q2.real)/2))
        es=dot(e,s)*(index*c-q)/(index*c+q)
        ep=dot(e,cross(s,k))*(m2*c-index*q)/(m2*c+index*q)
        k=advance(k,n,-2*c)
        e=tuple(es*si+ep*pi for si,pi in zip(s,cross(s,k)))
        flux.append(norm2(e))
    z=body["z"]+body[5]+body[6]
    if angle:
        h=dot(p[:2],k[:2])
        a=dot(k[:2],k[:2])
        t=(iv.sqrt(h*h+a*(body[3]**2-dot(p[:2],p[:2])))-h)/a
        assert t>0
    if angle and p[2]+k[2]*t<z:
        p=advance(p,k,t)
        n=unit((p[0],p[1],0))
    else:
        p,n,t=ball(p,k,z,-body[6])
        assert p[2]>z
    geometry.append((p,t))
    s=unit(cross(k,n)) if angle else (D(1),D(0),D(0))
    c=dot(k,n)
    ss,pp=abs(dot(e,s))**2,abs(dot(e,cross(s,k)))**2
    assert c>0 and 0 in ss+pp-flux[-1]
    flux.append(transmitted(index,c,ss,pp))
    return flux,geometry,(c,ss,pp)
def fp(x):return float(mp.mpf(x.mid))
def test(name,seg,physical,native,product,compare):
    diff=abs(physical-D(native))
    assert physical.delta<D("1e-58") and (diff<eps or diff>eps)
    rounded=fp(physical)
    assert 2*physical>D(math.nextafter(rounded,-math.inf))+D(rounded)
    assert 2*physical<D(math.nextafter(rounded,math.inf))+D(rounded)
    cases.append(dict(name=name,segment=seg,expectedInterval=str(physical),expected=fp(physical),
        native=native,product=product,productVsNative=abs(product-native),
        productVsExpected=fp(abs(physical-D(product))),diagnosticVsNative=abs(compare-native),
        nearestBinary64VsNative=abs(fp(physical)-native),expectedVsNative=fp(diff),
        physicalMinChangeRequired=fp(diff-eps) if diff>eps else 0,
        requiresUlpShift=math.ceil(fp(diff-eps)/math.ulp(product)) if diff>eps else 0))
# No saved ray, power, field or detector sample enters the Cartesian model.
parts=[]
for line in read(root/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX').decode('utf-16').splitlines():
    a=line.split()
    if not a:continue
    if a[:2]==['WAVM','1']:wave=D(a[2])
    if a[0]=='NSOH':
        if len(parts)==3:break
        parts.append({})
    if a[0]=='NSOD':parts[-1][int(a[1])]=D(a[2])
    if a[0]=='NSOP':parts[-1]['z']=D(a[3])
body,die,emitter=parts
mat=json.loads(read(root/'src/OpticalSystemDesign.Core/Materials/Data/autolens-e58-materials.json'),parse_float=D)
entry=next(e for e in mat['Entries']if e['Name']=='pmma'and e['Catalog']=='MISC')
assert entry['Formula']==1
index=iv.sqrt(sum(x*wave**i for x,i in zip(entry['Coefficients'],[0,2,-2,-4,-6,-8],strict=True)))
model={a:led(a,b)for a,b in ((0,0),(20,35),(60,123),(120,17),(150,72))}
E=field(unit((D('.12'),D('.06'),D(1))))
axes=['xyz','x','y','z','xy','xz','yz','x','y','z']
projected=[sum(abs(e)**2 for e,k in zip(E,'xyz') if k in sel) for sel in axes]
cases=[]
native=js(here.parents[1]/'2026-12-08/remaining-24/native-led-paired/native-led-paired.json')
product=js(report/'comparison-led.json')
xyz_error=[];initial_inputs={}
for a,(flux,geometry,factors) in model.items():
    row=next(x for x in native if x['angle']==a)
    ref=row['rays'][0]['segments'][1:]
    q=next(x for x in product if x['angle']==a)
    assert q['native']==[r['intensity']for r in ref]
    shifted=led(a,row['phi'],row['rays'][0]['segments'][0])[0]
    initial_inputs[a]=dict(maxPhysicalChange=max(fp(abs(x-y))for x,y in zip(shifted,flux)),
        residualOnRecordedLaunch=max(fp(abs(power-D(r['intensity'])))for power,r in zip(shifted,ref)))
    for i,(power,reported,observed,comparison) in enumerate(zip(flux,ref,q['physical'],q['comparison'],strict=True)):
        test(f'LED-{a}',i+1,power,reported['intensity'],observed,comparison)
    for (p,t),r in zip(geometry,ref):
        xyz_error.append(fp(iv.sqrt(sum((x-D(r[k]))**2 for x,k in zip(p,'xyz')))))
detectors=js(here.parents[1]/'2026-12-06/continuation/detector-controls/native-detector-components.json')
cmp=js(report/'comparison-components.json')
additive={}
pixelRows=[]
for mir in (0,3):
    ref={r['flag']:r for r in detectors if r['polarized'] and r['mirroring']==mir}
    assert ref[0]['power']==1
    for flag,r in sorted(ref.items()):
        app=next(x for x in cmp if x['flag']==flag and x['mirror']==mir)
        assert r['power']==app['native']
        test(f'component-{flag}-mirror-{mir}',1,projected[flag],r['power'],app['PhysicalPowerWatts'],app['ComparisonPowerWatts'])
        occupied={29} if mir==0 else {18,21,26,29}
        assert len(r['pixels'])==48
        for i,reported in enumerate(r['pixels']):
            p=projected[flag]/len(occupied) if i in occupied else D(0)
            pixelRows.append(dict(mirror=mir,flag=flag,pixel=i,ideal=fp(p),native=reported,
                                  difference=fp(abs(p-D(reported)))))
    # Exact rational bound, with no reliance on a particular projection or phase model.
    assert all(sum(Fraction(p)for p in ref[i]['pixels'])==Fraction(ref[i]['power']) for i in range(10))
    d=2-sum(Fraction(ref[i]['power'])for i in (4,5,6))
    assert abs(d)>3*Fraction(1,10**12)
    additive[mir]=dict(exactPairSumDeficit=str(d),pairSumDeficit=float(d),necessaryMaxError=float(abs(d)/3))
# Is there a single real PMMA index that can fit both direct paths without changing
# their illumination? Normal-incidence T fixes the complete allowable interval n>=1.
t0=D(next(x['native'][-1] for x in product if x['angle']==0))
t60=D(next(x['native'][-1] for x in product if x['angle']==60))
def inverse(t):
    r=iv.sqrt(1-t)
    return (1+r)/(1-r)
lo,hi=inverse(t0+eps),inverse(t0-eps)
c,ss,pp=model[60][2]
# Above sqrt(2) and below sqrt(3), at 30 degrees incidence n*cos(t') is
# decreasing but still exceeds cos(i). Thus T_s decreases, T_p increases.
assert lo>iv.sqrt(2) and hi<iv.sqrt(3) and 0 in c-iv.sqrt(3)/2
bound=transmitted(hi,c,ss,0)+transmitted(lo,c,0,pp)
assert bound>t60+eps
leaves=[]
def leaf(which,a,b,condition,value,limit):
    assert value>limit
    leaves.append(dict(check=which,indexLeft=str(a),indexRight=str(b),condition=condition,
        guaranteedErrorLowerBound=str(value.a),mustExceed=str(limit.b)))
def check120():
    # Independent interval coverage. Recursively split only intervals where the
    # direct enclosure is too wide. Every point, including both ends, is covered.
    global index
    saved=index
    y=D(next(x['native'][-1]for x in product if x['angle']==120))
    intervals=[(lo.a,hi.b)]
    checked=[]
    try:
        while intervals:
            a,b=intervals.pop()
            index=D([a,b])
            delta=led(120,17)[0][-1]-y
            if delta>eps:
                leaf('120',a,b,'fails120',delta,eps)
                checked.append(delta.a)
                continue
            assert b-a>D('1e-18')
            mid=(a+b)/2
            intervals.extend(((a,mid.b),(mid.a,b)))
        return dict(totalSubintervals=len(checked),minimumResidualBound=str(min(checked)))
    finally:index=saved
def conflict150():
    # Can the 150 deg residual be removed with just a common PMMA index without
    # making the 60 deg result worse than the unmodified default product?
    global index
    saved=index
    y=D(next(x['native'][-1]for x in product if x['angle']==150))
    error=abs(D(next(x['physical'][-1]for x in product if x['angle']==60))-t60)
    intervals=[(lo.a,hi.b)]
    ruledOut=[]
    try:
        while intervals:
            a,b=intervals.pop()
            # The same monotone bounds as for the original range hold on every subset.
            low=transmitted(b,c,ss,0)+transmitted(a,c,0,pp)
            if low-t60>error:
                leaf('150 vs 60',a,b,'worsens60',low-t60,error)
                ruledOut.append('worsens60')
                continue
            index=D([a,b])
            delta=led(150,72)[0][-1]-y
            if delta<-eps:
                leaf('150 vs 60',a,b,'fails150',-delta,eps)
                ruledOut.append('fails150')
                continue
            assert b-a>D('1e-18')
            mid=(a+b)/2
            intervals.extend(((a,mid.b),(mid.a,b)))
        return dict(subintervals=len(ruledOut),worsens60=ruledOut.count('worsens60'),fails150=ruledOut.count('fails150'))
    finally:index=saved
result=dict(index=str(index),maxHitErrorMm=max(xyz_error),detector=additive,
    nativeLaunchSensitivity=initial_inputs,angle120WithSharedIndex=check120(),angle150WithSharedIndex=conflict150(),
    totalPixels=len(pixelRows),pixelFailures=sum(r['difference']>1e-12 for r in pixelRows),
    sharedIndex=dict(minimumIndex=str(lo),maximumIndex=str(hi),minimum60PowerLowerBound=str(bound),minErrorAt60=fp(bound-t60),excessOverThreshold=fp(bound-t60-eps)),
    maxDefaultPhysicalError=max(x['productVsExpected']for x in cases),
    unalteredFailures=sorted(set(x['name']for x in cases if x['productVsNative']>1e-12)),
    idealFailures=sorted(set(x['name']for x in cases if x['physicalMinChangeRequired']>0)),
    roundedFailures=sorted(set(x['name']for x in cases if x['nearestBinary64VsNative']>1e-12)),
    hashes=inputs)
assert result['unalteredFailures']==result['idealFailures']==result['roundedFailures'] and len(result['unalteredFailures'])==11
if repeat:
    initial=json.loads((here/'proof.json').read_bytes())
    for key in ('hashes','idealFailures','roundedFailures','detector','angle150WithSharedIndex','totalPixels','pixelFailures'):
        assert json.loads(json.dumps(result[key]))==initial[key], key
    with (here/'intervals.csv').open(encoding='utf8')as f:
        for old,new in zip(csv.DictReader(f),cases,strict=True):
            assert old['name']==new['name'] and int(old['segment'])==new['segment']
            assert float(old['expected'])==new['expected']
    with (here/'pixels.csv').open(encoding='utf8')as f:
        for old,new in zip(csv.DictReader(f),pixelRows,strict=True):
            assert float(old['ideal'])==new['ideal'] and float(old['native'])==new['native']
    print(f'{iv.dps} decimal digits: {len(cases)} interval centres and {len(pixelRows)} pixel results match 72-digit binary64 roundings.')
    raise SystemExit(0)
with (here/'intervals.csv').open('w',newline='',encoding='utf8')as f:
    wr=csv.DictWriter(f,fieldnames=list(cases[0]));wr.writeheader();wr.writerows(cases)
with (here/'pixels.csv').open('w',newline='',encoding='utf8')as f:
    wr=csv.DictWriter(f,fieldnames=list(pixelRows[0]));wr.writeheader();wr.writerows(pixelRows)
with (here/'index-intervals.csv').open('w',newline='',encoding='utf8')as f:
    wr=csv.DictWriter(f,fieldnames=list(leaves[0]));wr.writeheader();wr.writerows(leaves)
(here/'proof.json').write_text(json.dumps(result,indent=2),encoding='utf8')
print(json.dumps(result,indent=2))

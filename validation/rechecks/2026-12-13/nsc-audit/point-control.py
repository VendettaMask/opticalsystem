"""Independent exact cone mapping test, two published Sobol-coordinate variants on original #106 source."""
from compare import *
import math
def direction_numbers(order,second=0):
    values=[1<<31]
    if order==2:values.append(second<<30)
    while len(values)<32:
        next_=values[-order]^(values[-order]>>order)
        if order==2:next_^=values[-1]
        values.append(next_)
    return values
def coordinate(values,count=100000):
    j=np.arange(1,count+1,dtype=np.uint32)
    g=j^(j>>1)
    v=np.zeros(j.shape,np.uint32)
    for k,z in enumerate(values):
        v^=((g>>k)&1)*z
    return v/2**32
def project(u,v,half=30,width=3,n=100,interpolate=False):
    z=1-u*(1-math.cos(math.radians(half)));r=5*np.sqrt(1-z*z)/z
    # Detector-coordinate convention used in NonSequentialDetectorPixels.
    if interpolate:
        x=(r*np.cos(v*2*math.pi)/(2*width)+.5)*n-.5
        y=(r*np.sin(v*2*math.pi)/(2*width)+.5)*n-.5
        out=np.zeros(n*n)
        for j in (0,1):
            for k in (0,1):
                ix=np.floor(x).astype(int)+j;iy=np.floor(y).astype(int)+k
                w=(1-abs(x-ix))*(1-abs(y-iy))
                out+=np.bincount(n*iy+ix,weights=w,minlength=n*n)
        return out/len(u)
    x=np.ceil((r*np.cos(v*2*math.pi)/(2*width)+.5)*n)-1
    y=np.ceil((r*np.sin(v*2*math.pi)/(2*width)+.5)*n)-1
    return np.bincount((n*y+x).astype(int),minlength=n*n)/len(u)
u=coordinate(direction_numbers(1))
out={}
for k in (1,3):
    v=coordinate(direction_numbers(2,k));det=project(u,v)
    out[k]={}
    for mode,source in [('native',load(106)),('local',load(106,True))]:
        y=np.asarray(source['original']['detectors']['4']['pixels'])
        out[k][mode]=deltas(det,y)
    print(k,out[k])
if (base/'point-native.json.gz').exists():
    controls=[]
    for i,tests in json.load(gzip.open(base/'point-native.json.gz')).items():
        for case in tests:
            expected=case.pop('grid');count=case['count'];u=coordinate(direction_numbers(1),count)
            for k in (1,3):
                v=coordinate(direction_numbers(2,k),count)
                d=project(u,v,case['half'],case['width'],case['px'])
                case['chord' if k==1 else 'old']=deltas(d,expected)
                if i=='6':
                    b=project(u,v,case['half'],case['width'],case['px'],True)
                    case['chordLinear'if k==1 else 'oldLinear']=deltas(b,expected)
            case['id']=i
            print(case)
            controls.append(case)
    out['extra']=controls
(base/'point-control.json').write_text(json.dumps(out,indent=2))

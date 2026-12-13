"""Separate coded support changes from RGB errors. Only reads rendered images and independent probes."""
from pathlib import Path
import numpy as np
from PIL import Image
import json, csv
here = Path(__file__).resolve().parent
session = here.parents[1]
archive = session.parent/'2026-11-29/full-resolution-image/native'

def rgb(path):
    with Image.open(path) as image:
        assert image.size == (640, 480)
        return np.asarray(image.convert('RGB'), dtype=np.int16)

def intervals(mask):
    p = np.flatnonzero(np.diff(np.r_[False,mask,False])).reshape(-1,2)
    return [(int(a),int(b-1)) for a,b in p]

results = {}
for item in json.loads((session/'verification/full-verification.json').read_bytes())['samples']:
    name = item['rimAudit']['name']
    app = rgb(session/'verification'/(name+'.png'))
    ref, xcode, ycode = [rgb(archive/name/(s+'.png')) for s in ('photo-on','code-x-code','code-y-code')]
    err = abs(ref-app)
    assert err.max() == item['current']['full']['max'] and err.mean() == item['current']['full']['mae']
    supported = (xcode != 0)&(ycode != 0)
    high = np.max(err,axis=2)>=64
    assert np.count_nonzero(high) == item['rimAudit']['current']['pixelsAtLeast64']
    y,x,k = np.where(err >= 64)
    hist = {}
    for i,j,a in zip(y,x,k):
        group = str(j)+' '+ 'RGB'[a] + (' live' if supported[i,j,a] else ' blank')
        hist.setdefault(group, []).append(int(i))
    groups = {}
    for key, rows in hist.items():
        j,c,_=key.split()
        diff=err[rows,int(j),'RGB'.index(c)]
        groups[key]=dict(rows=intervals(np.isin(np.arange(480),rows)),count=len(rows),maximum=int(diff.max()))
    residuals = []
    for k in range(3):
        m = np.fromfile(here/'bin/latest'/f'{name}-{k}.bin','<f8')[:2*480*640].reshape(480,640,2)
        u,v=m[:,-2,:].T
        physical=(u>=-.5)&(v>=-.5)&(u<639.5)&(v<479.5)
        gap=~supported[:,-2,k] & physical
        # Test an exploratory two-position rule on both lenses and the independent plane.
        # No codebook value is used to produce the prediction. Rejected if any row differs.
        candidate = (m[:, -9,0]<632)&(m[:, -5,0]>636)
        residuals.append(dict(channel='RGB'[k],dark=intervals(gap),darkCount=int(gap.sum()),
            darkPeak=int(np.max(err[gap,-2,k],initial=0)),predicted=intervals(candidate),
            different=int(np.count_nonzero(gap!=candidate))))
    assert sum(group['count'] for group in groups.values()) == len(x)
    results[name]=dict(total=int(err.size),peak=int(err.max()),mae=float(err.mean()),pixelsAtLeast64=int(np.count_nonzero(high)),
        channelsAtLeast64=len(x),groups=groups,secondFromRight=residuals)
for file in ['controls','boundaries']:
    checks=[]
    for r in csv.DictReader((here.parent/'registration'/(file+'.csv')).open()):
        w=int(r['width'])
        s=float(r['scale'])-1
        mid=(w-1)/2
        candidate=((mid-8)*s < 1 < (mid-4)*s)
        for position in ['third','half']:
            dark=not r[position+'_x_minus_2'] and (mid-1)*s<1.5
            checks.append((dark,candidate))
    results[file]=dict(rows=len(checks),actual=sum(a for a,b in checks),predicted=sum(b for a,b in checks),
                       different=sum(a!=b for a,b in checks))
(here/'tail-audit.json').write_text(json.dumps(results,indent=2)+'\n',encoding='utf8')
for name,s in results.items():
    print(name, s.get('pixelsAtLeast64',s))

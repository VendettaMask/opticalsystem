"""Verify all pixels of the isolated RGB and explicit-wavelength native controls."""
from pathlib import Path
import hashlib,json,math,csv
import numpy as np
from PIL import Image
here=Path(__file__).resolve().parent
root=here.parents[4]
archive=here.parents[2]/'2026-11-29/full-resolution-image/native'
def read(name):
    return json.loads((here/(name+'.json')).read_bytes())
def digest(b):return hashlib.sha256(b).hexdigest()
def pixels(path):
    with Image.open(path) as f:
        a=np.asarray(f.convert('RGB'))
    assert a.shape==(480,640,3)
    return a
def checked(record):
    f=here/'obj'/record['name']/(record['tag']+'.bmp')
    a=pixels(f)
    assert digest(a.tobytes())==record['output']
    assert record['width']==640 and record['height']==480
    if record['mode']=='123':
        assert record['actual123'] and not record['actualRGB']
    elif record['mode']=='rgb':
        assert record['actualRGB'] and not record['actual123']
    return a
def error(a,b):
    d=np.abs(a.astype(np.int16)-b)
    y,x,c=np.unravel_index(d.argmax(),d.shape)
    return dict(changed=np.count_nonzero(d,axis=(0,1)).tolist(),
                maximum=d.max(axis=(0,1)).tolist(),mae=d.mean(axis=(0,1)).tolist(),
                firstMaximumXYC=[int(x),int(y),'RGB'[c]] if d.max()>0 else None)
def pair(a,b):
    assert all(a[k]==b[k] for k in ['source','inputLens','pitch','name','geometric','field'])
    return error(checked(a),checked(b))
probes=read('dispersion')
assert all(r['name']=='train' for r in probes)
ref=checked(probes[0]); rows=[]
for p in probes[1:]:
    a=(ref[:,:,2].astype(np.int16)-1)//4
    b=(checked(p)[:,:,2].astype(np.int16)-1)//4
    d=np.where((a>=0)&(b>=0),((b-a+32)%64)-32,0)
    rows.append([p['waves'][2],int(d[:,320:].sum()-d[:,:320].sum()),*pair(probes[0],p)['changed']])
assert rows[-1][1:]==[0,0,0,0]
with (here/'wavelength-null.csv').open('w',newline='') as f:
    w=csv.writer(f)
    w.writerow(['blueMicrometers','signedAddressDifference','redBytes','greenBytes','blueBytes'])
    w.writerows(rows)
base={(p['name'],p['tag']):p for p in read('base')}
captures={(p['name'],p['tag']):p for p in read('holdout')}
summary=dict(pixelsPerFrame=640*480,bytesPerFrame=640*480*3,equalFrames=0,cases=[])
for n in dict.fromkeys(r['name'] for r in captures.values()):
    for kind in ['codes','image']+(['verify-fixed'] if n!='train' else []):
        r=captures[n,kind+'-rgb']
        exact=captures[n,kind+'-0.4653']
        assert exact['waves']==[.606,.535,.4653]
        v=dict(name=n,kind=kind,referenceRGB=r['output'],explicit4653=pair(r,exact))
        assert v['explicit4653']['changed']==[0,0,0] and r['output']==exact['output']
        summary['equalFrames']+=1
        if kind!='verify-fixed':
            prior=captures[n,kind+'-0.465']
            assert prior['waves']==[.606,.535,.465]
            v['explicit465']=pair(r,prior)
            assert v['explicit465']['changed'][:2]==[0,0] and v['explicit465']['changed'][2]>0
            if kind=='image':
                a=checked(r)[:,:,2]; b=checked(prior)[:,:,2]
                delta=np.abs(a.astype(np.int16)-b)
                v['interiorMaximumDifference']=int(delta[16:-16,16:-16].max())
                v['right16MaximumDifference']=int(delta[:,-16:].max())
                v['blueChecks']=[dict(x=x,y=y,nativeRGB=int(a[y,x]),explicit465=int(b[y,x]))
                    for x,y in [(638,218),(638,221),(638,245),(59,213),(620,233),(639,422),(639,469)]]
        if n!='train':
            previous=base[n,{'image':'rgb-photo','codes':'rgb','verify-fixed':'rgb-fixed'}[kind]]
            assert previous['waves']!=exact['waves']
            v['originalWavelengthRGB']=pair(r,previous)
            assert previous['output']==r['output']
            if kind=='image':
                original=root/'src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal'/(n+'.ZMX')
                assert digest(original.read_bytes())==r['inputLens']
                old=pixels(archive/n/'photo-on.png')
                v['archivedNative']=error(old,checked(r))
                assert digest(old.tobytes())==r['output']
        elif kind=='image':
            for b in (.4652999,.4653001):
                probe=captures[n,kind+'-'+str(b)]
                v[str(b)]=pair(r,probe)
                assert v[str(b)]['changed'][2]>0
        summary['cases'].append(v)
assert summary['equalFrames']==8
for n,records in read('chief').items():
    for r in records:
        pitch=lambda k:math.dist(r[k][0][:2],r[k][1][:2])/math.sqrt(2)
        assert r['inverseScale']==pitch('green')/pitch('blue')
        assert r['pitch']==captures[n,'verify-fixed-rgb']['pitch']
    print(n,[r['inverseScale'] for r in records])
print('Total pairs:',summary['equalFrames'],'matching all',summary['equalFrames']*summary['bytesPerFrame'],'bytes')
(here/'summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')

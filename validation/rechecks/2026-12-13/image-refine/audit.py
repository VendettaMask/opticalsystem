"""Recheck every detector value, unchanged reference files and display-only effects."""
from pathlib import Path
from PIL import Image
import hashlib
import json
import numpy as np
import sys

here=Path(__file__).resolve().parent
archive=here.parents[1]/'2026-11-29/full-resolution-image/native'
w,h=640,480
row,col=np.indices((h,w))
inside=(row>=16)&(row<h-16)&(col>=16)&(col<w-16)
regions=dict(full=col>=0,inside=inside,border=~inside,right=col>=w-16)
raw=here/'bin'
def read_rgb(p):
    with Image.open(p) as im:
        assert im.size==(w,h)
        return np.asarray(im.convert('RGB'),dtype=np.int16)
def sha(rgb): return hashlib.sha256(rgb.astype(np.uint8).tobytes()).hexdigest()
def compare(im,ref):
    diff=np.abs(im-ref)
    results={}
    for key,mask in regions.items():
        err=diff[mask]
        y,x,c=np.argwhere((diff==err.max())&mask[:,:,None])[0]
        results[key]=dict(count=int(err.size),peak=int(err.max()),mae=float(err.mean()),absRGB=err.sum(0).tolist(),
                at=[int(x),int(y),'RGB'[c]],actual=int(im[y,x,c]),native=int(ref[y,x,c]))
    return dict(sha256=sha(im),native=sha(ref),regions=results)
def quantize(a):
    return np.rint(a*255/a.max()).astype(np.int16)
def render(path,name):
    return quantize(np.stack([np.fromfile(path/f"{name}-{ch}.bin",'<f8')[-h*w:].reshape(h,w) for ch in range(3)],axis=2))
def view(path,name):
    return quantize(np.fromfile(path/(name+'.grid'),'<f8').reshape(3,h,w).transpose(1,2,0))
def peaks(v):
    return np.stack([v[y:y+32,x:x+32].max((0,1)) for y in (65,225,385) for x in (90,303,516)]).tolist()
def persist(path,name,im):
    path.mkdir(exist_ok=True)
    Image.fromarray(im.astype('uint8')).save(path/(name+'.png'))
def regress(previous,current):
    for region in regions:
        a=previous['regions'][region];b=current['regions'][region]
        assert b['peak']<=a['peak'] and b['mae']<=a['mae'] and np.all(np.array(b['absRGB'])<=a['absRGB']),(region,a,b)
generate='--capture' in sys.argv
out={}
for name in ('Binocular_System','Beam Expander'):
    photo=read_rgb(archive/name/'photo-on.png')
    grid=read_rgb(archive/name/'psf32.png')
    if generate:
        for stage in ('before','angles','final'):
            path=raw/stage
            persist(here/('grid-'+stage),name,view(path,name))
        assert np.array_equal(render(raw/'before',name),read_rgb(here/'before'/(name+'.png')))
        persist(here/'final',name,render(raw/'final',name))
        for ch in range(3):
            for ext in ('psf','bin'):
                file=f'{name}-{ch}.{ext}'
                assert (raw/'angles'/file).read_bytes()==(raw/'final'/file).read_bytes(),file
    im={stage:compare(read_rgb(here/stage/(name+'.png')),photo) for stage in ('before','final')}
    regress(im['before'],im['final'])
    views={stage:read_rgb(here/('grid-'+stage)/(name+'.png')) for stage in ('before','angles','final')}
    diag={k:dict(compare(v,grid),fieldMaxRGB=peaks(v)) for k,v in views.items()}
    for prev in ('angles','before'):
        for key in ('peak','mae'):
            assert diag['final']['regions']['full'][key]<=diag[prev]['regions']['full'][key]
    out[name]=dict(image=im,grid=diag,nativeGridMaxRGB=peaks(grid))
    for k,v in {**im,**{'grid-'+k:t for k,t in diag.items()}}.items():
        print(name,k,*(f"{m['mae']:.8f}/{m['peak']}" for m in v['regions'].values()))
report=here/'audit.json'
if report.exists():
    previous=json.loads(report.read_bytes())
    for k in out:
        for group in ('image','grid'):
            assert previous[k][group]['before']==out[k][group]['before'],(k,group,'reference or baseline changed')
    if not generate:
        assert previous==out,'archive data changed'
if generate:
    observation={stage:(raw/stage/'core.sha256').read_text() for stage in ('before','angles','final')}
    (here/'capture-check.json').write_text(json.dumps(dict(core=observation,
        identicalRawPsfWeightsKernelsMappingsConvolutionsAndPixels=True,channelsCompared=6),indent=2)+'\n')
if generate or not report.exists():report.write_text(json.dumps(out,indent=2)+'\n')

"""Offline interpolation audit. Reads fixed Zemax references and saved double-precision intermediate planes."""
from pathlib import Path
import json, hashlib
import numpy as np
from scipy.ndimage import map_coordinates
from PIL import Image

root=Path(__file__).resolve().parents[6]
accuracy=root/'validation/rechecks/2026-12-12/accuracy'
out=Path(__file__).resolve().parent
out.mkdir(parents=True,exist_ok=True)
def photo(path):
    with Image.open(path) as im: return np.asarray(im.convert('RGB'),dtype=np.int16)
def mae_peak(v,ref,mask=None):
    d=np.abs(v.astype(np.int16)-ref.astype(np.int16))
    if mask is not None: d=d[mask]
    return dict(mae=float(d.mean()),rms=float(np.sqrt(np.mean(d.astype(float)**2))),max=int(d.max()),
                channels64=int((d>=64).sum()),pixels64=int((d.max(axis=-1)>=64).sum()) if d.ndim==3 else None)
def lanczos(source,x,y,a=3):
    h,w=source.shape
    ix=np.floor(x).astype(int);iy=np.floor(y).astype(int)
    total=np.zeros(x.shape);weight=np.zeros(x.shape)
    for dy in range(-a+1,a+1):
        yy=iy+dy;wy=np.sinc(y-yy)*np.sinc((y-yy)/a);wy[np.abs(y-yy)>=a]=0
        for dx in range(-a+1,a+1):
            xx=ix+dx;wx=np.sinc(x-xx)*np.sinc((x-xx)/a);wx[np.abs(x-xx)>=a]=0
            valid=(xx>=0)&(xx<w)&(yy>=0)&(yy<h)
            q=wx*wy*valid
            total+=source[np.clip(yy,0,h-1),np.clip(xx,0,w-1)]*q
            weight+=q
    return np.divide(total,weight,out=np.zeros_like(total),where=weight!=0)

cases={}
for name in ('Binocular_System','Beam Expander'):
    ref=photo(root/'validation/rechecks/2026-11-29/full-resolution-image/native'/name/'photo-on.png')
    current=np.fromfile(accuracy/'verification'/f'{name}-rgb.bin',dtype='<f8').reshape(3,480,640)
    bins=accuracy/'interior/bin/data'
    methods={k:np.empty((3,480,640),dtype=np.float64) for k in ('nearest','bilinear','bicubic','lanczos3')}
    per=[]
    for ch in range(3):
        raw=np.fromfile(bins/f'{name}-{ch}.bin',dtype='<f8')
        n=640*480
        grid=raw[:2*n].reshape(480,640,2)
        src=raw[2*n:3*n].reshape(480,640)
        x=grid[:,:,0];y=grid[:,:,1]
        methods['nearest'][ch]=map_coordinates(src,[y,x],order=0,mode='constant',cval=0,prefilter=False)
        methods['bilinear'][ch]=map_coordinates(src,[y,x],order=1,mode='constant',cval=0,prefilter=False)
        methods['bicubic'][ch]=map_coordinates(src,[y,x],order=3,mode='constant',cval=0,prefilter=True)
        methods['lanczos3'][ch]=lanczos(src,x,y)
        per.append(dict(channel='RGB'[ch],dumpSha256=hashlib.sha256(raw.tobytes()).hexdigest(),gridRange=[float(x.min()),float(x.max()),float(y.min()),float(y.max())]))
    yy,xx=np.indices((480,640)); interior=(xx>=16)&(xx<624)&(yy>=16)&(yy<464)
    rows={}
    for method,planes in methods.items():
        # image simulation uses one shared peak normalization across RGB.
        peak=float(planes.max())
        predicted=np.rint(np.clip(planes/max(peak,1e-300),0,1)*255).astype(np.uint8).transpose(1,2,0)
        curpred=np.rint(np.clip(current,0,1)*255).astype(np.uint8).transpose(1,2,0)
        rows[method]={
            'toZemaxFull':mae_peak(predicted,ref),
            'toZemaxInterior':mae_peak(predicted,ref,interior),
            'toCoreOutput':mae_peak(predicted,curpred),
            'peakAtNativeDifference':None,
            'prewarpPeak':peak}
        err=np.max(np.abs(predicted.astype(np.int16)-ref.astype(np.int16)),axis=-1)
        y0,x0=np.unravel_index(np.where(interior,err,-1).argmax(),err.shape)
        rows[method]['interiorPeak']={'x':int(x0),'y':int(y0),'channelDifference':int(err[y0,x0]),'core':curpred[y0,x0].tolist(),'native':ref[y0,x0].tolist(),'candidate':predicted[y0,x0].tolist()}
    cases[name]={'nativeReferenceSha256':hashlib.sha256((root/'validation/rechecks/2026-11-29/full-resolution-image/native'/name/'photo-on.png').read_bytes()).hexdigest(),
                 'rgbBinSha256':hashlib.sha256((accuracy/'verification'/f'{name}-rgb.bin').read_bytes()).hexdigest(),
                 'settings':'same saved 640x480 input/output, RGB, 32x32 pupil, 32x32 PSF, no crop',
                 'planes':per,'methods':rows}
(out/'interpolation-results.json').write_text(json.dumps(cases,indent=2),encoding='utf-8')
print(json.dumps({n:v['methods'] for n,v in cases.items()},indent=2))

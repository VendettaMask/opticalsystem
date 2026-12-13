"""Compare full angular images in detector coordinates. All metrics include the original reference and every RGB sample."""
import hashlib, json, sys
from pathlib import Path
import numpy as np
from PIL import Image
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
from matplotlib.colors import PowerNorm

here=Path(__file__).resolve().parent
checks=here.parents[1]
current=here/(sys.argv[1] if len(sys.argv)>1 else 'after')
def read(path): return json.loads(path.read_text(encoding='utf-8-sig'))
def rgb(path):
    with Image.open(path) as im:
        assert im.size==(640,480)
        return np.array(im.convert('RGB'), dtype=np.int16)
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest().upper()
prev=read(here/'before/image-comparison.json')
now=read(current/'image-comparison.json')
Y,X=np.indices((480,640))
border=(X<16)|(X>=624)|(Y<16)|(Y>=464)
def metrics(a,b,mask):
    delta=np.abs(a-b)
    q=delta[mask].astype('float64')
    y,x,k=map(int,np.unravel_index(np.where(mask[:,:,None],delta,-1).argmax(),delta.shape))
    return dict(nPixels=int(mask.sum()),nChannels=int(q.size),mae=float(q.mean()),rmse=float(np.sqrt(np.mean(q*q))),
        maximum=int(delta[y,x,k]),firstPeak=[x,y,'RGB'[k]],actual=int(a[y,x,k]),reference=int(b[y,x,k]),
        channelsAtLeast64=int((q>=64).sum()),pixelsAtLeast64=int((q.max(axis=1)>=64).sum()))
def stats(a,b):
    return {k:metrics(a,b,m) for k,m in [('whole',X>=0),('border16',border),('interior',~border),
        ('top16',Y<16),('right16',X>=624),('left16',X<16),('bottom16',Y>=464)]}
plt.rcParams.update({'font.size':10,'axes.spines.top':False,'axes.spines.right':False})
fig,ax=plt.subplots(2,4,figsize=(15.8,6.7),layout='constrained')
edge,ae=plt.subplots(2,2,figsize=(12,6.2),layout='constrained')
summary=[]
for row,(a,b) in enumerate(zip(prev,now,strict=True)):
    name=a['Name']
    assert name==b['Name'] and a['outcome']==b['outcome']=='Success'
    assert {k:v for k,v in a['settings'].items() if k!='OutputFile'}=={k:v for k,v in b['settings'].items() if k!='OutputFile'}
    reference=checks/'2026-11-29/full-resolution-image/native'/name/'photo-on.png'
    assert sha(reference)==a['referenceSha256']==b['referenceSha256']
    p=name+'.png'
    ref=rgb(reference)
    old=rgb(here/'before'/p)
    new=rgb(current/p)
    assert np.array_equal(old,rgb(checks/'2026-12-08/remaining-24/final-images'/p))
    result=dict(name=name,referenceSha256=sha(reference),sourceSha256=sha(Path(b['settings']['SourceFile'])),
        before=stats(old,ref),after=stats(new,ref),times=[a['seconds'],b['seconds']],completeParity=False)
    controls={}
    for scale in (2,4):
        other=rgb(checks/'2026-12-08/continuation/native-source-convergence'/name/f'source-x{scale}.png')
        controls[f'x{scale}']=dict(before=stats(old,other),after=stats(new,other))
    result['independentSourceDensityDiagnostics']=controls
    spots=[(638,245),(478,340),(320,0)] if row==0 else [(639,204),(172,334)]
    result['fixedCoordinates']=[dict(x=x,y=y,reference=ref[y,x].tolist(),before=old[y,x].tolist(),after=new[y,x].tolist())for x,y in spots]
    summary.append(result)
    label='Binocular' if row==0 else 'Beam expander'
    for i,(photo,title) in enumerate([(ref,'Zemax 26.1'),(new,'Current output')]):
        ax[row,i].imshow(photo)
        ax[row,i].set_title(f'{label}   /   {title}')
        ax[row,i].axis('off')
    for i,(photo,tag) in enumerate([(old,'before'),(new,'after')]):
        stats0=result[tag]
        delta=np.abs(photo-ref).max(axis=2)
        assert delta.size==307200
        d=stats0['whole']
        assert d['maximum']==[a,b][i]['maximum'] and abs(d['mae']-[a,b][i]['mae'])<1e-12
        im=ax[row,i+2].imshow(delta,norm=PowerNorm(.5,vmin=0,vmax=200),cmap='magma',interpolation='nearest')
        ax[row,i+2].set_title(f"{tag.capitalize()}    max {d['maximum']}    RMS {d['rmse']:.3f}")
        ax[row,i+2].axis('off')
        x,y,_=d['firstPeak']
        ax[row,i+2].scatter([x],[y],s=95,marker='o',edgecolors='#00dcef',facecolors='none',clip_on=False)
        z=ae[row,i]
        z.imshow(delta[:,624:].T,norm=im.norm,cmap='magma',aspect='auto',extent=(-.5,479.5,639.5,623.5),interpolation='nearest')
        z.set_title(f"{label}   /   {tag}     max {stats0['right16']['maximum']}")
        z.set_xlabel('Detector row y')
        z.set_ylabel('Detector column x')
        z.set_yticks([624,629,634,639])
        if x>=624:z.scatter([y],[x],s=70,edgecolors='#00dcef',facecolors='none',clip_on=False)
for canvas,axes,title,dest in [(fig,ax,'640 x 480   |   full-frame absolute RGB error','all-pixels.png'),
                               (edge,ae,'Rightmost 16 columns   |   detail of the full-frame comparison','edges.png')]:
    canvas.colorbar(im,ax=axes,ticks=[0,1,4,16,36,64,100,144,196],label='Largest absolute channel difference (8-bit)')
    canvas.suptitle(title,fontsize=16)
    canvas.savefig(current/dest,dpi=140)
(current/'accuracy.json').write_text(json.dumps(summary,indent=2),encoding='utf8')
for v in summary:
    print(v['name'],[(k,v[k]['whole'],v[k]['interior']['maximum'])for k in ('before','after')])

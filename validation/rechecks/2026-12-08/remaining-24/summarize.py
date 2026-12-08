"""Full-frame audit; all statistics include every native RGB channel and detector pixel."""
import json, hashlib, sys
from pathlib import Path
import numpy as np
from PIL import Image
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
repo=Path(sys.argv[1]); root=Path(__file__).resolve().parent
def read(p): return json.loads(p.read_text(encoding='utf-8-sig'))
def write(name,data): (root/name).write_text(json.dumps(data,indent=2,ensure_ascii=False),encoding='utf8')
images=root/'final-images'
audit=read(images/'nsc-import-audit.json')
blocked=[r for r in audit if r['mode']=='NSC' and not r['CanApply']]
write('remaining-ledger.json',blocked)
lines=['# 当前纯非序列阻断台账','','导入可执行计数不是原生精度认证。没有忽略活动字段、代换几何或放宽数值门槛。','',
       '| 文件 | 当前真实阻断 |','| --- | --- |']
for row in blocked:
    messages=list(dict.fromkeys(v['Message'] for v in row['blocking']))
    lines.append('| `'+row['file'].replace('\\','/')+'` | '+'<br>'.join(messages).replace('|','／')+' |')
(root/'remaining-ledger.md').write_text('\n'.join(lines)+'\n',encoding='utf8')
write('import-count.json',dict(originals=len(audit),nsc=sum(r['mode']=='NSC' for r in audit),
    executable=sum(r['mode']=='NSC' and r['CanApply'] for r in audit),blocked=len(blocked),
    originalBytesPreserved=all(r['bytesPreserved'] for r in audit)))
comparisons=read(images/'image-comparison.json'); results=[]
fig,axes=plt.subplots(2,4,figsize=(15,8),constrained_layout=True)
edge,ea=plt.subplots(2,3,figsize=(10,8),constrained_layout=True)
for row,case in enumerate(comparisons):
    name=case['Name']; native=repo/'validation/rechecks/2026-11-29/full-resolution-image/native'/name/'photo-on.png'
    before=root.parent/'remaining-25-edge/final-images'/(name+'.png'); after=images/(name+'.png')
    arrays=[np.asarray(Image.open(p).convert('RGB')).astype(np.int16) for p in (native,before,after)]
    assert all(a.shape==(480,640,3) for a in arrays)
    reference,old,new=arrays; d0=np.abs(old-reference);d1=np.abs(new-reference)
    def stats(delta):
        maximum=int(delta.max()); y,x,c=np.unravel_index(delta.argmax(),delta.shape)
        return dict(maximum=maximum,mae=float(delta.mean()),peak=dict(x=int(x),y=int(y),channel='RGB'[c]),
            pixelCount=640*480,channelCount=640*480*3)
    results.append(dict(file=name,before=stats(d0),after=stats(d1),beforeAfterMaximum=int(np.abs(new-old).max()),
        referenceSha256=hashlib.sha256(native.read_bytes()).hexdigest(),numericalParityCertified=False))
    for col,(a,label) in enumerate(zip((reference,old,new,d1.max(axis=2)),('Zemax reference','Before','Current','Max-channel absolute difference'))):
        ax=axes[row,col]
        if col<3: ax.imshow(a.astype(np.uint8))
        else: fig.colorbar(ax.imshow(a,cmap='inferno',vmin=0,vmax=255),ax=ax,shrink=.7)
        ax.set_title(name+'\n'+label); ax.axis('off')
    for col,(a,label) in enumerate(zip((d0.max(axis=2),d1.max(axis=2),np.abs(new-old).max(axis=2)),('Before vs Zemax','Current vs Zemax','Current vs before'))):
        ax=ea[row,col]
        im=ax.imshow(a[:,624:640],extent=(623.5,639.5,479.5,-.5),aspect='auto',cmap='inferno',vmin=0,vmax=255)
        edge.colorbar(im,ax=ax,shrink=.8);ax.set_title(name+'\n'+label);ax.set_xlabel('Full-frame X');ax.set_ylabel('Full-frame Y')
fig.suptitle('640 x 480 full frames - original gates retained; parity NOT passed')
edge.suptitle('Right-edge diagnostic view only; all metrics use the complete 640 x 480 image')
fig.savefig(root/'full-frame-before-current.png',dpi=140);edge.savefig(root/'edge-before-current.png',dpi=140);plt.close('all')
write('image-before-current.json',results)
corefile=root/'core-final-no-reduction/core-led-full.json'
if corefile.exists():
    stages=read(corefile); reports=[]
    for folder in ('native-led-radius-strict','native-led-radius-saved-settings'):
        if not (root/folder/'native-led-full.json').exists(): continue
        for n in read(root/folder/'native-led-full.json'):
            c=next((r for r in stages if r['stage']==n['stage']),None)
            if c is None: continue
            d=c['detectors'][0]; actual=np.sum([np.asarray(v) for v in d['flux'].values()],axis=0); expected=np.asarray(n['flux'])
            assert len(actual)==len(expected)==n['pixelsRadial']*n['pixelsAzimuth']
            delta=np.abs(actual-expected);i=int(delta.argmax());reports.append(dict(reference=folder,stage=n['stage'],
                pixels=len(actual),maximumWatts=float(delta.max()),maeWatts=float(delta.mean()),peakPixelOneBased=i+1,
                corePowerWatts=float(actual.sum()),nativePowerWatts=float(expected.sum()),nativeStatus=n['status'],
                nativeCompletedLaunchCountVerified=False,sameIncidentRays=False,numericalParityCertified=False))
    write('led-full-pixel-comparison.json',reports)
    complete=len(stages)==3
    reopened=None
    if complete:
        e=stages[1]['detectors'];r=stages[2]['detectors'];diff=0.
        for a,b in zip(e,r):
            for wavelength,values in a['flux'].items(): diff=max(diff,float(np.max(np.abs(np.asarray(values)-b['flux'][wavelength]))))
        reopened=dict(maximumFluxDifferenceWatts=diff,allRecordedFieldsEqual=e==r,energyEqual=stages[1]['energy']==stages[2]['energy'])
    write('led-full-summary.json',dict(completedStages=len(stages),complete=complete,sourceRaysPerStage=[s['sourceRays'] for s in stages],
        reopen=reopened,stages=[dict(stage=s['stage'],energy=s['energy'],detectors=[{k:v for k,v in d.items() if k not in ('flux','hits')} for d in s['detectors']]) for s in stages]))
spiralfile=root/'core-final-no-reduction/core-spiral-full.json'
if spiralfile.exists():
    stages=read(spiralfile);complete=len(stages)==3;reports=[]
    for n in read(root/'native-spiral-full/native-spiral-full.json'):
        c=next((r for r in stages if r['stage']==n['stage']),None)
        if c is None: continue
        d=c['detectors'][0];actual=np.sum([np.asarray(v) for v in d['PowerByWavelength'].values()],axis=0);expected=np.asarray(n['flux'])
        assert len(actual)==len(expected)==n['width']*n['height']
        delta=np.abs(actual-expected);reports.append(dict(stage=n['stage'],pixels=len(actual),maximumWatts=float(delta.max()),maeWatts=float(delta.mean()),
            corePowerWatts=float(actual.sum()),nativePowerWatts=float(expected.sum()),nativeStatus=n['status'],
            nativeCompletedLaunchCountVerified=False,sameIncidentRays=False,numericalParityCertified=False))
    write('spiral-full-pixel-comparison.json',reports)
    write('spiral-full-summary.json',dict(complete=complete,completedStages=len(stages),sourceRaysPerStage=[s['sourceRays'] for s in stages],
        reopen=None if not complete else dict(allRecordedFieldsEqual=stages[1]['detectors']==stages[2]['detectors'],energyEqual=stages[1]['energy']==stages[2]['energy']),
        stages=[dict(stage=s['stage'],energy=s['energy']) for s in stages]))
print(json.dumps(dict(images=[dict(file=r['file'],before=r['before']['maximum'],after=r['after']['maximum']) for r in results],
    executable=sum(r['mode']=='NSC' and r['CanApply'] for r in audit),blocked=len(blocked)),ensure_ascii=False))

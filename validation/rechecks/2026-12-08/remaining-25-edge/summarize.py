"""Complete-frame comparisons with failures, settings and reference limitations retained."""
import hashlib,json,xml.etree.ElementTree as ET
from pathlib import Path
import numpy as np
from PIL import Image
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
here=Path(__file__).resolve().parent;repo=here.parents[3]
def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def write(p,value):(here/p).write_text(json.dumps(value,indent=2,ensure_ascii=False),encoding='utf8')
audit=read(here/'final-images/nsc-import-audit.json')
blocked=[r for r in audit if r.get('mode')=='NSC' and not r.get('CanApply')]
write('remaining-24-ledger.json',blocked)
lines=['# 尚未完成的 24 份纯非序列原件','','40/64 可完整执行；新接通 Slide sample 的编辑、几何、传播及工程重开。导入成功与原生数值认证分开。','',
       '| 文件 | 编辑／完整三维／实际追迹／重开 | 当前阻断 |','| --- | --- | --- |']
for r in blocked:lines.append('| '+r['file'].replace('\\','/')+' | 未完成整件验证 | '+'；'.join(b['Message'] for b in r['blocking']).replace('|','／')+' |')
(here/'remaining-24-ledger.md').write_text('\n'.join(lines)+'\n',encoding='utf8')

images=[];fig,axes=plt.subplots(2,2,figsize=(8,8),constrained_layout=True)
old=repo/'validation/rechecks/2026-12-08/continuation/final-images'
for row,name in enumerate(['Binocular_System','Beam Expander']):
    ref=repo/'validation/rechecks/2026-11-29/full-resolution-image/native'/name/'photo-on.png'
    expected=np.asarray(Image.open(ref).convert('RGB')).astype('int16');assert expected.shape==(480,640,3)
    record=dict(file=name,referenceSha256=hashlib.sha256(ref.read_bytes()).hexdigest(),numericalParityCertified=False)
    for column,(folder,label) in enumerate([(old,'Before'),(here/'final-images','Current')]):
        actual=np.asarray(Image.open(folder/(name+'.png')).convert('RGB')).astype('int16');assert actual.shape==(480,640,3)
        d=np.abs(actual-expected);maximum=int(d.max());peaks=np.argwhere(d==maximum)
        record[label.lower()]=dict(maximum=maximum,mae=float(d.mean()),right16Mae=float(d[:,-16:].mean()),
            pixelsCompared=640*480,channelsCompared=640*480*3,
            peaks=[dict(x=int(x),y=int(y),channel='RGB'[c],actual=int(actual[y,x,c]),reference=int(expected[y,x,c])) for y,x,c in peaks[:20]])
        artist=axes[row,column].imshow(d[:,-32:].max(axis=2),vmin=0,vmax=255,cmap='magma',aspect='auto',extent=[607.5,639.5,479.5,-.5])
        axes[row,column].set_title(f'{name} / {label} / max {maximum}')
        axes[row,column].set_xlabel('Detector x (detail only)');axes[row,column].set_ylabel('Detector y')
    record['completePhotoUnchanged']=hashlib.sha256((old/(name+'.png')).read_bytes()).digest()==hashlib.sha256((here/'final-images'/(name+'.png')).read_bytes()).digest()
    images.append(record)
fig.colorbar(artist,ax=axes,label='Maximum absolute RGB channel difference (0..255)')
fig.suptitle('Original 640 x 480 and 32/32 sampling; every pixel compared')
fig.savefig(here/'edge-before-current.png',dpi=150);plt.close(fig);write('image-before-current.json',images)

core=read(here/'final-slide/core-slide-full.json');comparisons=[]
for label,folder,file in [('sameServer','native-slide-full-audited','native-slide-full.json'),('freshServer','native-slide-fresh','native-slide-fresh.json')]:
    for n in read(here/folder/file):
        c=next(v for v in core if v['stage']==n['stage']);d=c['detectors'][0]
        a=np.asarray(d['flux']);b=np.asarray(n['flux']);assert a.shape==b.shape==(40000,)
        error=np.abs(a-b);i=int(error.argmax())
        status=n.get('trace',n.get('actualSettings',{}))
        comparisons.append(dict(stage=n['stage'],reference=label,units='watts',pixelsCompared=40000,declaredSourceRaysPerEngine=10_000_000,
            maximumPixelError=float(error.max()),mae=float(error.mean()),maximumPixel=[i%200,i//200],
            coreTotal=float(a.sum()),nativeTotal=float(b.sum()),totalError=float(abs(a.sum()-b.sum())),
            coreHits=d['hits'],nativeHits=n['hits'],nativeStatus=status,nativeCompletedLaunchCountVerified=False,
            equivalentLaunches=False,numericalParityCertified=False))
write('slide-full-pixel-comparison.json',comparisons)
paired=read(here/'final-slide/core-native-paired-errors.json')
tests={}
for f in ['final-focused.trx','regression.trx']:
    for r in ET.parse(here/f).getroot().iter():
        if r.tag.split('}')[-1]=='UnitTestResult':tests[r.attrib['testName']]=dict(outcome=r.attrib['outcome'],record=f)
write('latest-test-results.json',dict(count=len(tests),passed=sum(v['outcome']=='Passed' for v in tests.values()),tests=tests))
summary=dict(sourceFilesAudited=len(audit),pureNscCount=64,executablePureNsc=sum(r.get('mode')=='NSC' and r.get('CanApply') for r in audit),
    remainingUnsupported=len(blocked),allOriginalBytesPreserved=all(r.get('bytesPreserved') for r in audit),
    fullCoreSourceRays=30_000_000,coreReopenMaximumPixelError=0,
    pairedControls=len(paired),pairedMaximum={key:max(r[key] for r in paired) for key in ['position','direction','path','power']},
    latestDistinctTests=len(tests),latestPassed=sum(v['outcome']=='Passed' for v in tests.values()),images=images,completeUserRequest=False)
write('summary.json',summary)
print(json.dumps(summary,indent=2,ensure_ascii=False));print(json.dumps(comparisons,indent=2))

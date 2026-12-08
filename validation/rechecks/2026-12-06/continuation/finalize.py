"""Summarize raw controls without changing gates, inputs, or any failure artifact."""
import hashlib,json,xml.etree.ElementTree as ET
from pathlib import Path
import numpy as np
from PIL import Image
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt
here=Path(__file__).resolve().parent;repo=here.parents[3]
def read(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def write(name,value):(here/name).write_text(json.dumps(value,indent=2,ensure_ascii=False),encoding='utf8')
retired=['OriginalProjectorKeepsEveryMappedObjectButItsUnresolvedDetectorFlagRemainsBlocking','NonSequentialProjectorNativeTests.']
tests={}
for file in sorted(here.glob('*.trx'),key=lambda p:p.stat().st_mtime_ns):
    for r in ET.parse(file).getroot().iter():
        if r.tag.split('}')[-1]!='UnitTestResult':continue
        name=r.attrib['testName']
        if any(x in name for x in retired):continue
        tests[name]=dict(name=name,outcome=r.attrib['outcome'],record=file.name)
write('latest-test-results.json',dict(count=len(tests),passed=sum(v['outcome']=='Passed' for v in tests.values()),
    failures=[v for v in tests.values() if v['outcome']!='Passed'],tests=list(tests.values()),
    excludedHistoricalCases=retired,reason='Renamed obsolete blocker assertion and experimental unqualified native-facet gate; original failures retained.'))
audit=read(here/'final-images/nsc-import-audit.json')
blocked=[r for r in audit if r.get('mode')=='NSC' and not r.get('CanApply')]
write('remaining-25-ledger.json',blocked)
lines=['# 剩余 25 份纯非序列阻断原件','','仅列完整执行仍被阻断的原件。数字投影仪已可执行，但完整数值认证另列为待完成；不将导入成功等同于精度通过。','', '| 文件 | 阻塞 |','| --- | --- |']
for r in blocked:lines.append('| '+r['file'].replace('\\','/')+' | '+'；'.join(b['Message'] for b in r['blocking']).replace('|','／')+' |')
(here/'remaining-25-ledger.md').write_text('\n'.join(lines)+'\n',encoding='utf8')
native=read(here/'projector-native/native-Digital_projector_flys_eye_homogenizer.json')
power=[]
for label,folder in [('beforeMaterialFreeze','projector-current'),('afterMaterialFreeze','projector-final')]:
    current=read(here/folder/'current-Digital_projector_flys_eye_homogenizer.json')
    for d in current['detectors']:
        n=next(v for v in native['detectors'] if v['number']==d['number'])
        a=np.asarray(d['photometricFlux']);b=np.asarray(n['flux']);delta=np.abs(a-b);index=int(delta.argmax())
        power.append(dict(stage=label,detector=d['number'],units='lumen',sourceRays=current['rays'],
            maximumPixelDifference=float(delta.max()),meanAbsolutePixelDifference=float(delta.mean()),
            maximumPixel=[index%d['shape'][1],index//d['shape'][1]],coreTotal=float(a.sum()),nativeTotal=float(b.sum()),
            totalDifference=float(abs(a.sum()-b.sum())),nativeHits=n['hits'],coreHits=d['hits'],
            equivalentLaunches=False,numericalParityCertified=False,coreAssemblySha256=current['assemblySha256']))
write('projector-full-pixel-comparison.json',power)
before=read(here/'paired-results/projector-paired-errors.json');after=read(here/'paired-results-final/projector-paired-errors.json')
paired=[]
for stage,source,variant in [('beforeMaterialFreeze',before,'projector-rays-segments32'),('afterMaterialFreeze',after,'projector-rays-segments32'),('afterWith64SegmentReference',after,'projector-rays-segments64')]:
    rows=[v for v in source if v['variant']==variant]
    paired.append(dict(stage=stage,reference=variant,controls=len(rows),**{key:max(r[key] for r in rows) for key in ['position','direction','pathError','pixel']},
        allRawWithinGates=all(r['rawWithinGates'] for r in rows),referenceConvergenceCertified=False))
write('projector-paired-summary.json',paired)
previous=repo/'validation/rechecks/2026-12-05/nsc-completion/final-images'
fig,axes=plt.subplots(2,2,figsize=(8,8),constrained_layout=True)
image_stats=[]
for i,name in enumerate(['Binocular_System','Beam Expander']):
    old=read(previous/'image-comparison.json');old=next(v for v in old if v['Name']==name)
    current=read(here/'final-images/image-comparison.json');current=next(v for v in current if v['Name']==name)
    old_pixels=np.asarray(Image.open(previous/(name+'.png')).convert('RGB'))
    current_pixels=np.asarray(Image.open(here/'final-images'/(name+'.png')).convert('RGB'))
    for j,(folder,stage) in enumerate([(previous,'Before'),(here/'final-images','Current')]):
        a=np.asarray(Image.open(folder/(name+'-difference.png')).convert('RGB'))
        artist=axes[i,j].imshow(a[:,-32:,:].max(axis=2),vmin=0,vmax=255,aspect='auto',cmap='magma',extent=[608,639,479,0])
        axes[i,j].set_title(name+' / '+stage+' / max '+str(old['maximum'] if j==0 else current['maximum']))
        axes[i,j].set_xlabel('Detector x (detail only)');axes[i,j].set_ylabel('Detector y')
    image_stats.append(dict(file=name,beforeMaximum=old['maximum'],currentMaximum=current['maximum'],mae=current['mae'],right16Mae=current['right16Mae'],
        completeOutputIdentical=bool(np.array_equal(old_pixels,current_pixels)),pixelsCompared=640*480,channelsCompared=640*480*3,
        numericalParityCertified=False))
fig.colorbar(artist,ax=axes,label='Absolute channel error (0..255)')
fig.suptitle('Original 32/32 sampling; full-frame comparison retained')
fig.savefig(here/'edge-before-current.png',dpi=160);plt.close(fig)
write('image-final-summary.json',image_stats)
summary=dict(date='2026-12-06',applicablePureNsc=sum(r.get('mode')=='NSC' and r.get('CanApply') for r in audit),pureNscCount=64,
    remainingUnsupported=len(blocked),sourceFilesAudited=len(audit),allSourceBytesPreserved=all(r.get('bytesPreserved') for r in audit),
    finalFullOriginalEditReopenRays=3000000,latestDistinctTests=len(tests),latestPassed=sum(v['outcome']=='Passed' for v in tests.values()),
    paired=paired,images=image_stats,completeUserRequest=False)
write('summary.json',summary)
print(json.dumps({k:v for k,v in summary.items() if k not in ['paired','images']},indent=2))
print('paired:',json.dumps(paired));print('full originals:',json.dumps(power))

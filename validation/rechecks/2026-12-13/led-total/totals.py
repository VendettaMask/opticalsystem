"""Power ledger and full 181 x 180 polar detector comparisons, unchanged sample files."""
from pathlib import Path
import hashlib,numpy as np, json, gzip
base=Path(__file__).resolve().parent
crystal=base.parent/'crystal'
def read(path):return json.loads(path.read_text(encoding='utf8'))
def summary(a,b):
    difference=np.abs(a-b);i=int(difference.argmax())
    return dict(count=int(a.size),signed=float((a-b).sum()),mae=float(difference.mean()),peak=float(difference.flat[i]),
        rms=float(np.sqrt(np.mean(np.square(a-b)))),peakRadial=i%181,peakAzimuth=i//181,
        radialRms=float(np.std((a-b).sum(0))),azimuthRms=float(np.std((a-b).sum(1))))
source=base.parents[3]/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX'
sha=hashlib.sha256(source.read_bytes()).hexdigest()
nominal=read(crystal/'native-led.json')['cases']
assert nominal['led']['sha']==sha
result=dict(sha=sha,groups={},reruns={})
core=[];refs=[]
def check(key,j,a,q,b):
    assert a.size==b.size==181*180
    assert q.get('count',None)==j['LaunchedRays']==1_000_000
    assert j['SourceSha256'].lower()==sha and np.isfinite(a).all() and np.isfinite(b).all()
    power=float(a.sum()); target=float(b.sum()); loss=q.get('errors',q.get('errorPower'))
    result['groups'][key]=dict(count=j['LaunchedRays'],coreHash=j['hash'],sourceW=q.get('source',q.get('sourcePower')),coreTotal=power,nativeTotal=target,
        energyBalance=j['EnergyBalance'],nativeDeadRayReported=loss,unassignedResidualAfterSubtractingReportedDeadEnergy=power-target-loss,fullDetector=summary(a,b))
for phase in ('original','edited','reopened'):
    j=read(crystal/f'led-{phase}.json')
    a=np.array(list(j['detectors'][0]['flux'].values())).sum(axis=0).reshape(180,181)
    q=nominal['led'][phase]
    b=np.array(read(crystal/f'native-led-{phase}.json')).reshape(180,181)
    check(phase,j,a,q,b);core.append(a);refs.append(b)
assert np.array_equal(core[1],core[2])
result['strictAborts']={name:nominal['led-strict'][name]for name in ('original','edited','reopened')}
result['reruns']['originalNativeEditedVsReopened']=summary(refs[1],refs[2])
if (base/'native.json').exists():
    recent=read(base/'native.json');assert recent['sha']==sha
    for key,q in recent['cases'].items():
        if q.get('count')!=1_000_000 or not (base/(key+'-power.bin.gz')).is_file():continue
        if not q['ignoreErrors']:result['strictAborts'][key]=q;continue
        a=core[0];b=np.frombuffer(gzip.decompress((base/(key+'-power.bin.gz')).read_bytes()),'<f8').reshape(180,181)
        j=read(crystal/'led-original.json')
        check(key,j,a,q,b)
        result['reruns']['nativeOriginalVs'+key]=summary(refs[0],b)
if (base/'distance.json').exists():
    distance=read(base/'distance.json')
    assert distance['sha']==sha
    result['distanceControls']={}
    for key,row in distance['cases'].items():
        if key=='nominal':continue
        q=row['measurement']
        assert q['count']==1_000_000 and q['success'] and q['ignoreErrors']
        b=np.frombuffer(gzip.decompress((base/(key+'-power.bin.gz')).read_bytes()),'<f8').reshape(180,181)
        result['distanceControls'][key]=dict(requested=row['distance'],effective=row['properties']['NonSequentialData']['GlueDistanceInLensUnits'],
            dead=q['errorPower'],threshold=q['threshold'],source=q['sourcePower'],detector=float(b.sum()),
            fullDetector=summary(core[0],b),nativeOriginalVsControl=summary(refs[0],b))
        print(key,result['distanceControls'][key]['effective'],q['errorPower'],b.sum(),summary(core[0],b))
(base/'totals.json').write_text(json.dumps(result,indent=2),encoding='utf8')
for name,entry in result['groups'].items():print(name,*(entry['fullDetector'][k]for k in ('signed','mae','peak')),entry['nativeDeadRayReported'],entry['unassignedResidualAfterSubtractingReportedDeadEnergy'])

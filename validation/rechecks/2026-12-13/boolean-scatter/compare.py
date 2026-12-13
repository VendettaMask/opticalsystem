"""Compare the saved full runs in native detector storage order and audit controls."""
from pathlib import Path
import json, hashlib
import numpy as np

here = Path(__file__).resolve().parent
def load(name): return json.loads((here/name).read_bytes())
native = load('report.json')
controls = load('controls.json')
assets = here.parents[3]/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'
for file, key in [(assets/'Geometry Creation'/native['file'], 'sourceSha256'),
                  (assets/'Objects/Apertures/letterC.uda', 'udaSha256')]:
    assert hashlib.sha256(file.read_bytes()).hexdigest() == native[key] == controls[key]
orig = native['cases']['original']
assert orig['inputSha'] == native['sourceSha256']
assert orig['full']['success'] and orig['full']['rays']==1_000_000 and orig['full']['errors']==0
summary = dict(originalFile=native['file'], nativeFull=orig['full'], nativeControls={})
for key, run in (native['cases'] | controls['cases']).items():
    control = run['control']
    if 'faces' in run:
        front = run['faces']['2'][1]
        copy = run['faces']['4'][0]
        assert front['FaceIs']==copy['FaceIs']==('ObjectDefault' if key in ('clearParent','clearBoth') else 'Reflective')
        assert front['CurrentScatterModel']==copy['CurrentScatterModel']=='Lambertian'
    if key in ('clearParent','clearBoth'):
        assert control['errors'] > 0
        summary['nativeControls'][key] = dict(deadRayErrors=control['errors'])
        continue
    assert control['success'] and control['errors']==0
    rows = load(key+'-rays.json')
    assert len(rows)==control['rays']
    regular, scattered, weights = [], [], []
    hits = 0
    for ray in rows:
        s = ray['segments']
        if s[1]['hitObj']==5:
            assert len(s)==2
            continue
        assert s[1]['hitObj']==4 and len(s)==5
        hits+=1
        normal = np.array([s[1][k+'Norm'] for k in 'xyz'])
        for index, child in enumerate(s[2:]):
            assert child['segmentParent']==1
            out = np.array([child[k] for k in 'lmn'])
            weights.append(abs(child['intensity']/s[1]['intensity'] - [.4,.2,.4][index]))
            if 'ScatteredFrom' in child['status']:
                scattered.append(float(out@normal))
                continue
            mom = np.array([0, .055*(index-1), 1])
            tangent = mom - mom.dot(normal)*normal
            spec = tangent + normal*np.sqrt(1 - tangent.dot(tangent))
            regular.append(float(np.linalg.norm(out-spec)))
    assert len(regular)+len(scattered)==3*hits
    assert not scattered or min(scattered)>0
    if key in ('none','noScatter'): assert not scattered
    if key=='all': assert not regular
    summary['nativeControls'][key] = dict(rays=len(rows),hits=hits,children=3*hits,
        scattered=len(scattered),regular=len(regular),maxAbsWeightError=max(weights),
        maxDirectionVectorError=max(regular,default=None),minScatteredCosine=min(scattered,default=None),
        meanScatteredCosine=float(np.mean(scattered)) if scattered else None)
if (here/'core.json').is_file():
    core = load('core.json')
    baseline = load('core-before-sobol.json')
    trial = load('probe/sobol6-stratified.json')
    audit = core['audit']
    balance = core['EnergyBalance']
    summary.update(coreBranches=core['TotalBranchCount'],balance=balance,audit=audit,detectors={})
    summary['nonCutoffTruncatedWatts'] = balance['TruncatedPowerWatts']-balance.get('BelowMinimumIntensityWatts',0.)
    summary['scatteredOrderFraction'] = audit['Diffuse']/audit['Orders']
    assert len(core['Detectors'])==2 and audit['Launched']==1_000_000
    assert 3*audit['Hits']==audit['Orders']
    assert abs(audit['FirstOrderSum']-audit['Hits']/1_000_000)<1e-9
    assert abs(balance['AccountedPowerWatts']-1)<1e-8
    for i, detector in enumerate(core['Detectors'],start=5):
        assert detector['DetectorName'] == {5:'straight through', 6:'diffracted'}[i]
        nx, ny = detector['PixelsX'], detector['PixelsY']
        a = np.array(load(f'original-{i}.json')).reshape(ny,nx)
        b = np.sum(list(detector['PowerByWavelength'].values()),axis=0).reshape(ny,nx)
        nativePower = orig['full']['detectors'][str(i)]
        corePower = detector['TotalPowerWatts']
        assert abs(np.sum(a)-nativePower)<1e-10 and abs(np.sum(b)-corePower)<1e-10
        d = b-a
        y,x = np.unravel_index(np.argmax(abs(d)), d.shape)
        prior = baseline['Detectors'][i-5]
        old = np.sum(list(prior['PowerByWavelength'].values()),axis=0).reshape(ny,nx)
        trialGrid = np.array(trial['detectors'][i-5]['grid']).reshape(ny,nx)
        oy,ox = np.unravel_index(np.argmax(abs(old-a)), a.shape)
        summary['detectors'][i] = dict(width=nx,height=ny,cellCount=d.size,nativePower=nativePower,
            corePower=corePower,signedErrorWatts=corePower-nativePower,relativeError=(corePower-nativePower)/nativePower,
            maeWatts=float(np.mean(abs(d))),rmsWatts=float(np.sqrt(np.mean(d*d))),maxAbsErrorWatts=float(abs(d[y,x])),
            x0=int(x),y0=int(y),nativeAtMax=float(a[y,x]),coreAtMax=float(b[y,x]),
            beforeSobol=dict(power=prior['TotalPowerWatts'],signedErrorWatts=prior['TotalPowerWatts']-nativePower,
                maeWatts=float(np.mean(abs(old-a))),maxAbsErrorWatts=float(np.max(abs(old-a))),x0=int(ox),y0=int(oy)),
            isolatedToProductMaximumWatts=float(np.max(abs(trialGrid-b))))
else:
    print("Missing core.json, checking only the native control rays.")
print(json.dumps(summary,indent=2))
(here/'comparison.json').write_text(json.dumps(summary,indent=2)+'\n',encoding='utf-8')
if 'nonCutoffTruncatedWatts' in summary:
    assert summary['nonCutoffTruncatedWatts']==0
    assert all(d['maeWatts']<=d['beforeSobol']['maeWatts'] for d in summary['detectors'].values())

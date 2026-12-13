"""No detector or vendor reference enters the product trace. Compare full maps,
then attribute residuals using the native saved file-lumens diagnostic alone."""
from pathlib import Path
import json,hashlib,re
import numpy as np
here=Path(__file__).resolve().parent
root=here.parents[3]
assets=root/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'
native=json.loads((here/'native.json').read_bytes())
local=json.loads((here/'local.json').read_bytes())
table=np.loadtxt(root/'third_party/colorimetry/CIE_xyz_1931_2deg.csv',delimiter=',')
def sha(data):return hashlib.sha256(data).hexdigest()
result=[]
assert len(local)==len(native['cases'])==2
for index,(a,n) in enumerate(zip(local,native['cases'])):
    lens=(assets/a['relative']).read_bytes()
    control=(here/f'obj/control{index}.zmx').read_bytes()
    assert sha(lens)==n['original'] and sha(control)==n['sfile']
    src=lens.decode('utf-16')
    parameters=re.search(r'NSOH NSC_SFIL.*?(?=NSOH )',src,re.S)[0]
    P={int(i):float(x) for i,x in re.findall(r'NSOD (\d+) (\S+)',parameters)}
    lm=P[3]
    nm=float(re.search(r'WAVM 1 (\S+)',src)[1])*1000
    efficacy=683*np.interp(nm,table[:,0],table[:,2])
    dat=(assets/'Objects/Sources/Source Files'/n['source']).read_bytes()
    assert sha(dat)==native['dat']
    raw=np.frombuffer(dat[208:],dtype='<f4').reshape(-1,7).astype(float)
    u=raw[:,3:6];u=u/np.linalg.norm(u,axis=1)[:,None]
    positions=raw[:,:3]+a['PrePropagation']*u
    flux=raw[:,6]
    xy=positions[:,:2]+u[:,:2]/u[:,2:]*(5-positions[:,2:3])
    hit=(u[:,2]>0)&(np.max(abs(xy),axis=1)<11)
    cells=a['Rows']*a['Columns']
    before=a['before']
    assert n['launches']==before['TotalBranchCount']==cells*len(raw)
    assert int(hit.sum())*cells==before['hits']==n['hits']
    assert n['success'] and n['errors']==0 and a['identicalReopen'] and a['faces']>0
    local_grid=np.asarray(before['pixels'])
    native_grid=np.asarray(n['grid'])
    assert len(native_grid)==len(local_grid)==31*31
    assert np.array_equal(local_grid*2,a['doubled']['pixels'])
    # Compare at a common standard-observer conversion, not normalized by peak or total.
    delta=local_grid-native_grid/efficacy
    reference_flux=lm/efficacy*cells
    expected=reference_flux*flux[hit].sum()/flux.sum()
    pixel=np.floor((xy[hit]+11)*(31/22)).astype(int)
    independent=np.bincount(pixel[:,1]*31+pixel[:,0],weights=flux[hit]*reference_flux/flux.sum(),minlength=961)
    # Read-only P7 is intentionally only used in this post-hoc native diagnostic.
    weights=(flux*len(raw)/P[7]).astype(np.float32).astype(np.float64)
    attributed=weights*lm*cells/len(raw)
    report=dict(file=a['relative'],wavelengthNm=nm,lumensPerElement=lm,efficacy=efficacy,
        fileLumensReadback=P[7],arrayElements=cells,rays=n['launches'],hits=n['hits'],
        sourceWatts=before['EnergyBalance']['SourcePowerWatts'],nativeSourceWatts=n['watts'],
        detectorWatts=before['TotalPowerWatts'],nativeDetectorWatts=n['detectorWatts'],
        sourceDeltaWatts=before['EnergyBalance']['SourcePowerWatts']-n['watts'],
        detectorDeltaWatts=before['TotalPowerWatts']-n['detectorWatts'],pixels=len(delta),
        maxPixelDeltaWatts=float(abs(delta).max()),meanPixelDeltaWatts=float(abs(delta).mean()),
        independentGeometryAndFluxMaxPixelDeltaWatts=float(abs(local_grid-independent).max()),
        independentGeometryAndFluxTotalDeltaWatts=before['TotalPowerWatts']-expected,
        diagnosticOnlySourceResidualWatts=float(attributed.sum()-n['watts']),
        diagnosticOnlyDetectorResidualWatts=float(attributed[hit].sum()-n['detectorWatts']),
        nativeLumenTotal=n['power'],reopenIdentical=a['identicalReopen'],editedDoublePowerEveryPixel=True)
    result.append(report)
    print(json.dumps(report,indent=2))
(here/'error.json').write_text(json.dumps(result,indent=2))


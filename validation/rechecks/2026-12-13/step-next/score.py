"""Compare raw arrays without cropping or any image registration. Output units are explicitly watts."""
import json, gzip
import numpy as np
from pathlib import Path
base=Path(__file__).resolve().parent
def read(name):return json.loads((base/(name+'.json')).read_text(encoding='utf8'))
def grid(name):
    raw=gzip.decompress((base/(name+'.gz')).read_bytes())
    a=np.frombuffer(raw,dtype='<f8').reshape(101,101)
    assert np.isfinite(a).all() and (a>=0).all()
    return a

trace=read('trace')
shape,=read('geometry')
display=read('display')
cie=np.loadtxt(base.parents[3]/'third_party/colorimetry/CIE_xyz_1931_2deg.csv',delimiter=',')
efficacy=683.*float(cie[cie[:,0]==465,2].item())
data=dict(wavelengthNanometers=465,lumensPerWatt=efficacy,cases={})
for stage in ('original','edited','reopened'):
    core=read('core-'+stage)
    native=trace['cases'][stage]
    assert trace['sha256'].upper()==core['SourceSha256']
    assert core['originalSha256']==core['SourceSha256'] and len(core['merit'])==17
    assert core['Sha256'].lower()==shape['sha256'] and core['BoundaryDeviation']
    assert native['success'] and native['dead']==0 and native['ignore']=='Always' and native['visible']
    assert core['scale']==native['scale']==(1 if stage=='original' else 1.05)
    assert native['surfaces']==display['surfaceCount']==core['Surfaces']==shape['topology']['faces']==86
    assert core['LaunchedRays']==native['launched']==100000 and core['TotalSegmentCount']==829694
    assert core['PixelsX']*core['PixelsY']==native['pixels']==10201
    assert core['geo'][0]['faces']==display['triangles']
    assert all(p['Visible'] for p in core['geo']) and not core['geo'][0]['Enabled']
    assert len(core['geo'])==5 and all(p['faces']>0 for p in core['geo'][:4])
    a=grid('core-'+stage)
    b=grid('native-'+stage)/efficacy
    if stage=='original':
        stable=a
        reference=b
    d=abs(a-b)
    row,col=np.unravel_index(np.argmax(d),d.shape)
    assert np.array_equal(a,stable)
    data['cases'][stage]=dict(pixels=d.size,launchCount=core['LaunchedRays'],nativePowerW=b.sum(),corePowerW=a.sum(),
      signedPowerDifferenceW=a.sum()-b.sum(),maeW=d.mean(),maximumW=d.max(),
      worstColumn=int(col),worstRow=int(row),nativeAtWorstW=b[row,col],coreAtWorstW=a[row,col],
      above1eMinus12W=int(np.count_nonzero(d>1e-12)),corePixelChangeW=float(np.max(abs(a-stable))),
      nativePixelChangeW=float(np.max(abs(b-reference))))
diagnostic=grid('diagnostic')
delta=np.abs(diagnostic-reference)
data['attributionOnly']=dict(
    method='CAD unchanged. Reweight saved DAT flux from P7 with float32 relative weight in independent collector only.',
    normalProductRun=False, pixels=delta.size, signedPowerDifferenceW=diagnostic.sum()-reference.sum(),
    maximumW=delta.max(),maeW=delta.mean(),above1eMinus12W=int(np.count_nonzero(delta>1e-12)))
# Control from another system consisting of the same DAT plus a single flat detector.
# Its native photometric/radiometric ratio is independent of the freeform grid.
control=read('../ray-file/native')['cases'][0]
assert control['original']==trace['sha256'] and control['success'] and control['errors']==0
assert control['launches']==100000 and len(control['grid'])==31*31
conversion=control['power']/control['detectorWatts']
physical=grid('native-original')/conversion
diff=np.abs(diagnostic-physical)
data['attributionOnly']['withIndependentSingleDetectorRatio']=dict(
    controlLumensPerWatt=conversion,detectorControlPixels=len(control['grid']),
    signedPowerDifferenceW=diagnostic.sum()-physical.sum(),maximumW=diff.max(),maeW=diff.mean())
print(json.dumps(data,indent=2))
(base/'score.json').write_text(json.dumps(data,indent=2),encoding='utf8')


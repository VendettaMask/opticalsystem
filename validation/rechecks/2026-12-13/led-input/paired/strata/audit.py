"""Full-grid, fixed-reference comparisons, with no normalization or excluded cells."""
import numpy as np
import json, gzip, hashlib
from pathlib import Path
import sys
root=Path(__file__).resolve().parent
parent=root.parent
bin=root/'bin'
def read(path):return json.loads(path.read_bytes())
def sha(buf):return hashlib.sha256(buf).hexdigest().upper()
def digest(path):return sha(path.read_bytes())
def flatten(a):
    x=np.asarray(a,dtype='<f8')
    assert x.shape==(32580,) and np.all(np.isfinite(x)) and x.min()>=0
    return x
def local(doc):
    d=doc['detectors'][0]
    assert doc['LaunchedRays']==1000000 and (d['PixelsX'],d['PixelsY'])==(181,180)
    assert len(doc['detectors'])==1 and len(d['flux'])==2
    return flatten(np.array(list(d['flux'].values())).sum(axis=0))
def stats(a,b):
    diff=a-b
    delta=np.abs(diff)
    return dict(cells=int(delta.size),deltaW=float(diff.sum()),maeW=float(delta.mean()),
               rmsW=float(np.sqrt(np.mean(diff*diff))),peakW=float(delta.max()),
               peakRadial=int(delta.argmax()%181),peakAzimuth=int(delta.argmax()//181))
def compare(x,y):
    return dict(mae=y['maeW']<=x['maeW'],peak=y['peakW']<=x['peakW'],
                absoluteTotal=abs(y['deltaW'])<=abs(x['deltaW']))
paired=read(parent/'paired.json')
checks=read(root/'checks.json')
assert len(checks)==16 and checks[-1]['n']==1_000_000 and checks[-1]['blue']==500_000
records=read(parent/'native-spread.json')['records']
def extract(path,library):
    doc=read(path)
    assert doc['hash']==digest(library)
    assert doc['SourceSha256']==paired['source']
    a=local(doc)
    return doc,a,dict(library=doc['hash'],sha=digest(path),gridW=float(a.sum()),gridHash=sha(a.tobytes()),branches=doc['TotalBranchCount'],
          hits=sum(sum(h)for h in doc['detectors'][0]['hits'].values()),balance=doc['EnergyBalance'])
def stable(d):return {k:v for k,v in d.items() if k!='hash'}
dll='OpticalSystemDesign.Core.dll'
lib=bin/'host/bin/Release/net10.0'/dll
recheck='--offline' in sys.argv
if recheck:
    data=read(root/'trial.json')
    grid=gzip.decompress((root/'sum.f64.gz').read_bytes())
    assert all(sample['gridHash']==sha(grid) for sample in data['strata'].values())
    actual={s:flatten(np.frombuffer(grid,'<f8')) for s in data['strata']}
else:
    before=read(parent/'bin/control/led-fixed.json')
    d,x,ordinary=extract(bin/'unchanged/led-fixed.json',lib)
    assert stable(d)==stable(before)
    sobol={};d0=None
    for key in ('reference','trial'):
        path=bin/'sobol/bin'/key
        obj,x,sobol[key]=extract(path/'led-fixed.json',path/dll)
        if d0 is None:d0=obj
        else:assert stable(obj)==stable(d0)
    assert sobol['reference']['library']==paired['cores']['control'] and sobol['trial']['library']==ordinary['library']
    strata={}; actual={}
    for stage in ('fixed','edited','reopened'):
        path=bin/'strata'/('led-'+stage+'.json')
        d,actual[stage],strata[stage]=extract(path,lib)
        assert stable(d)['geometry']==stable(before)['geometry']
        assert np.array_equal(actual[stage],actual['fixed'])
    assert strata['edited']['sha']==strata['reopened']['sha']
    (root/'sum.f64.gz').write_bytes(gzip.compress(actual['fixed'].tobytes(),mtime=0))
    data=dict(source=paired['source'],strata=strata,ordinary=ordinary,sobol=sobol,
              unchangedExceptDllHash=True,sourceCode=digest(root/'StratifiedVolume.cs'),
              tracer=digest(bin/'src/OpticalSystemDesign.Core/NonSequential/NonSequentialTracingEngine.cs'))
rows={}; nominal=[]; frames={}
cur=paired['outputs']['control']['fixed']['gridSha']
raw=gzip.decompress((parent/(cur+'.f64.gz')).read_bytes())
assert sha(raw).lower()==cur
current=flatten(np.frombuffer(raw,'<f8'))
for name,record in records.items():
    path=parent.parent.parent/record['file']
    assert digest(path)==record['sha']
    target=flatten(read(path) if path.suffix=='.json' else np.frombuffer(gzip.decompress(path.read_bytes()),'<f8'))
    frames[name]=target
    if record['group']=='r10_original': nominal.append(name)
    stage='fixed' if name not in ['edited','reopened'] else name
    new=stats(actual[stage],target)
    prior=paired['conic'][name]
    baseline=stats(current,target)
    assert baseline=={k:prior['after']['count' if k=='cells' else k] for k in new}
    rows[name]=dict(stage=stage,group=record['group'],referenceW=float(target.sum()),trial=new,
        current=baseline,againstCurrent=compare(baseline,new),
        againstBeforeConic=compare(prior['before'],new))
    print(name,*(f"{new[k]*m:.6f}" for k,m in [('maeW',1e6),('peakW',1e6),('deltaW',1e3)]),*rows[name]['againstCurrent'].values())
assert len(rows)==14
totals={k:{metric:sum(v[k][metric] for v in rows.values()) for metric in ('mae','peak','absoluteTotal')}
        for k in ('againstCurrent','againstBeforeConic')}
print(totals)
nominal_grids=np.asarray([frames[k] for k in nominal])
def nominal_summary(a):
    residual=a-nominal_grids
    return dict(maeW=float(np.abs(residual).mean()),mseW2=float((residual*residual).mean()))
observations=dict(controls=nominal,current=nominal_summary(current),trial=nominal_summary(actual['fixed']),
    sampleVarianceW2=float(np.var(nominal_grids,axis=0,ddof=1).mean()),peaks={})
for key in ['current','trial']:
    row=rows['original'][key]
    i=row['peakAzimuth']*181+row['peakRadial']
    observations['peaks'][key]=dict(index=i,currentW=float(current[i]),trialW=float(actual['fixed'][i]),
                                  nativeW={n:float(frames[n][i]) for n in nominal})
if recheck:
    assert data['comparisons']==rows and data['counts']==totals and data['nominal']==observations
else:
    data.update(comparisons=rows,counts=totals,nominal=observations)
    (root/'trial.json').write_text(json.dumps(data,indent=2,allow_nan=False)+'\n')

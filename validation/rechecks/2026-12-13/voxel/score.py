from pathlib import Path
import gzip,json,hashlib,numpy as np
base=Path(__file__).resolve().parent
shape=(25,101,101)
def read(name):return json.loads((base/name).read_bytes())
def matrix(name):return np.frombuffer(gzip.decompress((base/name).read_bytes()),'<f8').reshape(2,*shape)
def ddv(tag):
 data=gzip.decompress((base/(tag+'.DDV.gz')).read_bytes())
 assert np.array_equal(np.frombuffer(data,'<i4',count=3,offset=20),[101,101,25])
 if len(data)!=628+255025*40:raise ValueError(tag)
 return np.frombuffer(data,'<f8',offset=628).reshape(*shape,5).transpose(3,0,1,2)[:2]
def summary(a,b):
 out={}
 for channel,x,y in zip(('incidence','absorption'),a,b):
  d=x-y; j=np.unravel_index(np.argmax(np.abs(d)),shape)
  assert d.size==255025 and np.all(np.isfinite(d))
  out[channel]=dict(count=d.size,local=float(x.sum()),native=float(y.sum()),signed=float(d.sum()),mae=float(abs(d).mean()),
    rms=float(np.sqrt((d*d).mean())),max=float(abs(d).max()),xyz=list(map(int,reversed(j))),localPeakValue=float(x[j]),nativePeakValue=float(y[j]),
    over1eMinus12=int(np.sum(abs(d)>1e-12)))
 return out
r=read('polar.json')
assert r['toolDefaults']['UsePolarization']
report={'full':{},'events':{}}
for tag in ('original','edited','reopened'):
 native=ddv('polar-'+tag);core=matrix('core-'+tag+'.gz')
 meta=read('core-'+tag+'.json')
 row=r['cases']['polar-'+tag]
 assert row['rays']==[1_000_000]*2 and meta['LaunchedRays']==2_000_000 and meta['SourceSha256'].lower()==r['sha']
 for j in range(2):
  assert abs(native[j].sum()-row['pixel'][j+1][1])<1e-12
  assert np.array_equal(native[j].ravel()[[0,126500]], [row['pixel'][j+11][1],row['pixel'][j+21][1]])
 report['full'][tag]=summary(core,native)
 report['full'][tag]['nativeDeadPower']=row['dead']
for tag in ('sample','continued-original','continued-edited','polar-original','polar-edited'):
 report['events'][tag]=summary(matrix('events-'+tag+'.gz'),ddv(tag))
assert np.array_equal(matrix('core-edited.gz'),matrix('core-reopened.gz'))
report['reopen']=dict(bitwiseIdentical=True,independentNativeRepeat=summary(ddv('polar-edited'),ddv('polar-reopened')))
(base/'score.json').write_text(json.dumps(report,indent=2))
for k,v in report['full'].items():print(k,v)

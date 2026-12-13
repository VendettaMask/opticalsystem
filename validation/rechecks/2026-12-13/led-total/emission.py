"""Audit independent ZRD launches, and prepare the 3430 detector arrivals for the C# accumulator replay."""
import json,gzip,hashlib
from zrd import *
out={}
for key in ('sample','sample2'):
    raw=base/(key+'.zrd')
    packed=base/(key+'-events.bin.gz')
    if raw.exists():
        rays=list(read(key))
        data=np.concatenate(rays)
        keep=(data['segmentLevel']==0)
        if key=='sample':keep|=(data['hitObj']==4)
        payload=data[keep].tobytes()
        meta=dict(rays=len(rays),segments=len(data),sourceSha256=hashlib.sha256(raw.read_bytes()).hexdigest(),
                  eventSha256=hashlib.sha256(payload).hexdigest())
        packed.write_bytes(gzip.compress(json.dumps(meta).encode('ascii')+b'\n'+payload,mtime=0))
    header,payload=gzip.decompress(packed.read_bytes()).split(b'\n',1)
    meta=json.loads(header)
    assert hashlib.sha256(payload).hexdigest()==meta['eventSha256']
    data=np.frombuffer(payload,fmt)
    launches=data[data['segmentLevel']==0]; n=len(launches)
    assert n==meta['rays']
    assert np.all(launches['hitObj']==3) and np.all(launches['insideOf']==1)
    assert np.allclose(launches['intensity'],10/n,rtol=0,atol=0)
    for axis,offset,radius in [('x',0,.2),('y',0,.2),('z',1.6,.01),('l',0,1),('m',0,1),('n',0,1)]:
        assert np.max(np.abs(launches[axis]-offset))<=radius
    out[key]=dict(N=n,source=meta,means={a:float(launches[a].mean())for a in ('x','y','z','l','m','n')},
        variances={a:float(launches[a].var())for a in ('x','y','z','l','m','n')},
        bins={a:np.histogram(launches[a],bins=np.linspace(-1,1,11))[0].tolist()for a in ('l','m','n')},
        wavelengths={str(int(w*1000)):int((launches['xNorm']==w).sum()) for w in np.unique(launches['xNorm'])})
    if key=='sample':
        s=data[data['hitObj']==4]
        np.column_stack([s[k] for k in 'l m n intensity'.split()]).astype('<f8').tofile(base/'sample-arrivals.bin')
        grid=np.frombuffer(gzip.decompress((base/'sample-power.bin.gz').read_bytes()),'<f8').reshape(180,181)
        out[key]['detector']=dict(arrivals=len(s),Zrd=float(s['intensity'].sum()),spectrumIntegrated=float(grid.sum()))
(base/'emission.json').write_text(json.dumps(out,indent=2),encoding='utf8')
print(out['sample2']['means'],out['sample2']['variances'],out['sample2']['wavelengths'])

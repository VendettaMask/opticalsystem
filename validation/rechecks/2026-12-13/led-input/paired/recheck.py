"""Recompute the full comparisons without a build or the private binaries."""
from pathlib import Path
import gzip,hashlib,json
import numpy as np
root=Path(__file__).resolve().parent
groups=json.loads((root/'paired.json').read_bytes())
records=json.loads((root/'native-spread.json').read_bytes())['records']
def load_grid(variant,stage):
    key=groups['outputs'][variant][stage]['gridSha']
    buf=gzip.decompress((root/(key+'.f64.gz')).read_bytes())
    assert hashlib.sha256(buf).hexdigest()==key
    return np.frombuffer(buf,'<f8')
for name,record in records.items():
    f=root.parent.parent/record['file']
    buf=f.read_bytes()
    assert hashlib.sha256(buf).hexdigest().upper()==record['sha']
    x=np.array(json.loads(buf)) if f.suffix=='.json' else np.frombuffer(gzip.decompress(buf),'<f8')
    for block,pre,post in [('conic','before','after'),('separateRandom','control','split')]:
        entry=groups[block][name]
        for side,variant in [('before',pre),('after',post)]:
            y=load_grid(variant,entry['sourceStage'])
            assert x.shape==y.shape==(32580,)
            delta=y-x
            a=np.abs(delta)
            target=entry[side]
            assert (a.mean(),a.max(),delta.sum(),np.sqrt(np.mean(delta**2)))==(
                target['maeW'],target['peakW'],target['deltaW'],target['rmsW'])
            assert divmod(a.argmax(),181)==(target['peakAzimuth'],target['peakRadial'])
        print(block,name,entry['before']['maeW'],entry['after']['maeW'],entry['change']['deltaW'])
for v in ['split','control']:
    assert np.array_equal(load_grid(v,'edited'),load_grid(v,'reopened'))
assert np.array_equal(load_grid('control-off','fixed'),load_grid('split-off','fixed'))
print(len(records),'native grids, all 32580 cells checked')

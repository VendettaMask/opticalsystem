"""Check both independent random realizations in native detector storage order."""
import json,hashlib
from pathlib import Path
import numpy as np
here=Path(__file__).resolve().parent
repo=here.parents[3]
native=json.loads((here/'capture.json').read_bytes())
source=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Scattering'/native['file']
assert hashlib.sha256(source.read_bytes()).hexdigest()==native['sourceSha256']
trace=native['cases']['original']['trace']
assert trace['succeeded'] and not trace['deadRayErrors']
out=[]
for stage in ['solid-angle-core','core']:
    product=json.loads((here/(stage+'.json')).read_bytes())
    assert len(product['Detectors'])==len(trace['detectors'])==2
    for a,b in zip(product['Detectors'],trace['detectors']):
        raw=np.array(json.loads((here/f"original-{b['index']}.json").read_bytes())).ravel()
        data=np.array(list(a['PowerByWavelength'].values())).sum(axis=0)
        assert len(raw)==len(data)==101*101
        assert abs(data.sum()-a['TotalPowerWatts'])<1e-12 and abs(raw.sum()-b['totalPower'])<1e-12
        err=abs(data-raw)
        out.append(dict(stage=stage,index=b['index'],n=err.size,native=b['totalPower'],core=a['TotalPowerWatts'],
            diff=a['TotalPowerWatts']-b['totalPower'],mae=float(err.mean()),max=float(err.max()),
            indexMax=int(err.argmax()),lit=int(np.count_nonzero(data)),litNative=int(np.count_nonzero(raw))))
        print(stage,b['index'],out[-1]['diff'],out[-1]['lit'])
(here/'comparison.json').write_text(json.dumps(out,indent=2),encoding='utf-8')

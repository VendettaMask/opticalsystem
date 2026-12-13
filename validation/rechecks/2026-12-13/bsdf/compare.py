"""Use the original local detector axes and every cell, including zero-power cells."""
import json,hashlib
from pathlib import Path
import numpy as np
here=Path(__file__).resolve().parent
repo=here.parents[3]
out=[]
for tag,label in [('native',''),('importance',' with Importance Sampling')]:
    path=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Scattering'/('Tabular BSDF scattering surface'+label+'.ZMX')
    native=json.loads((here/(tag+'.json')).read_bytes())
    assert hashlib.sha256(path.read_bytes()).hexdigest()==native['sha256']
    core=json.loads((here/('core.json' if not label else 'core-importance.json')).read_bytes())
    raw=native['records'][0]
    assert raw['rays']==1000000 and raw['succeeded'] and not raw['errors']
    assert len(raw['detectors'])==len(core['Detectors'])
    assert core['TotalBranchCount']==(7000000 if label else 6000000)
    for n,a in zip(raw['detectors'],core['Detectors']):
        ref=np.array(n['grid'])
        data=np.array(list(a['PowerByWavelength'].values())).sum(axis=0).reshape(a['PixelsY'],a['PixelsX'])
        assert ref.shape==data.shape
        # ZOS-API GetAllDetectorDataSafe orders matrix columns in local x,
        # rows in local y. Both arrays use detector cell indices, not screen y.
        assert abs(data.sum()-a['TotalPowerWatts'])<1e-9
        assert abs(ref.sum()-n['power'])<1e-9
        delta=data-ref
        y,x=np.unravel_index(abs(delta).argmax(),data.shape)
        result=dict(file=path.name,detector=n['index'],sourceRays=raw['rays'],branches=core['TotalBranchCount'],
                    nativeWatts=n['power'],actualWatts=a['TotalPowerWatts'],deltaWatts=a['TotalPowerWatts']-n['power'],
                    cells=int(data.size),meanAbsWatts=float(abs(delta).mean()),maxAbsWatts=float(abs(delta).max()),
                    xy=[int(x),int(y)],pairedRandomRays=False)
        out.append(result)
        print(path.name,n['index'],result['deltaWatts'],result['maxAbsWatts'])
(here/'comparison.json').write_text(json.dumps(out,indent=2),encoding='utf-8')

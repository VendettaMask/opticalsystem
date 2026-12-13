"""Independent strict summary. An over-limit raw power ratio is a nonzero exit."""
import json
from pathlib import Path
out=Path(__file__).resolve().parent
def read(name):
    return json.loads((out/(name+'.json')).read_text())
def strict(data, key):
    return dict(count=len(data),maximum=max(x[key] for x in data),over1eMinus10=sum(x[key]>1e-10 for x in data))
before=read('wfno-before')
after=read('wfno-after')
reference=read('reference-errors')
power0=read('transmission-before-transmission')
power1=read('wfno-after-transmission')
assert len(before)==len(after)==5 and len(power0)==len(power1)==42 and len(reference)==6
assert all((a['glass'],a['wavelength'],a['ratio'])==(b['glass'],b['wavelength'],b['ratio']) for a,b in zip(power0,power1))
wfno=[dict(file=a['file'],before=a['errors']['WFNO']['delta'],after=b['errors']['WFNO']['delta'])
      for a,b in zip(before,after) if a['file']==b['file']]
assert len(wfno)==5
merit={op:max(r['errors'][op]['delta'] for r in after) for op in ('WFNO','TFNO','SFNO','EPDI','ISNA','ISFN')}
geo={op:max(s[op] for x in reference for s in x['samples']) for op in ('y','z','b','c','opticalPath')}
geo.update({op:max(x[op] for x in reference) for op in ('segment12','segment23')})
transmission={glass:dict(before=strict([x for x in power0 if x['glass']==glass],'error'),
                         after=strict([x for x in power1 if x['glass']==glass],'error'))
              for glass in ('N-BK7','F2','N-SF6')}
summary=dict(wfno=wfno,merit=merit,geometry=geo,transmission=transmission,
             rawPowerBefore=strict(power0,'error'),rawPowerAfter=strict(power1,'error'),
             signedPowerAfter=strict(reference,'error'))
result=json.dumps(summary,indent=2)
(out/'summary.json').write_text(result+'\n')
print(result)
if max(merit.values())>1e-10 or max(geo.values())>1e-10 or max(geo['b'],geo['c'])>1e-12: raise SystemExit('Geometry/merit exceeds limit')
if summary['rawPowerAfter']['over1eMinus10'] or summary['signedPowerAfter']['over1eMinus10']: raise SystemExit('Raw power ratios exceed 1e-10')

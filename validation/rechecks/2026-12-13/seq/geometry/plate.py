"""Independent convention check. Both the centered result and the original gates are retained."""
from pathlib import Path
import csv,json,math
here=Path(__file__).resolve().parent
load=lambda path:json.loads((here/path).read_bytes())
rules=load('residual-errors.json')['125']['policy']
native,local=(load(f'plate-{name}.json')['results'] for name in ('native','local'))
assert len(native)==len(local)==12
def check(delta,target,metric):
    g=rules[metric]
    assert math.isfinite(delta) and delta<=g['absolute']+g['relative']*abs(target)
table=[]
for original,actual in zip(native,local):
    assert original['id']==actual['id'] and original['sha256']==actual['sha256'].lower()
    assert len(original['configurations'])==len(actual['configurations'])==2
    for k,(x,y) in enumerate(zip(original['configurations'],actual['configurations']),1):
        assert x['epd']==y['epd'] and x['EFL']==x['EFFL']
        efl=x['EFL']
        f=abs(efl)/x['epd']
        efldiff=abs(y['oneSidedEFL']-efl)
        fdiff=abs(y['oneSidedF']-f)
        check(efldiff,efl,'EffectiveFocalLength')
        check(fdiff,f,'FNumber')
        diff=abs(y['differentialEFL']-y['centeredEFL'])
        assert diff<1e-9
        half,twice=abs(y['halfStepEFL']-efl),abs(y['doubleStepEFL']-efl)
        if k==2:assert min(half,twice)>1e-3
        table.append([original['id'],k,x['epd'],x['thickness'],original['axisDegrees'],original['f'],efl,
            y['oneSidedEFL'],efldiff,f,y['oneSidedF'],fdiff,y['centeredEFL'],y['differentialEFL'],diff,half,twice])
with (here/'plate.csv').open('w',newline='') as stream:
    w=csv.writer(stream)
    w.writerow(['variant','config','epdMm','thicknessMm','axisDeg','nominalFocusMm','nativeEflMm',
        'oneSidedEflMm','absErrorMm','nativeEflOverEpd','oneSidedF','absErrorF','centeredEflMm','symmetricDerivativeMm',
        'centeredDiffMm','halfStepErrorMm','doubleStepErrorMm'])
    w.writerows(table)
for config in (1,2):
    subset=[r for r in table if r[1]==config]
    print(config,max(r[8] for r in subset),max(r[11] for r in subset),max(r[14] for r in subset),min(r[15] for r in subset),min(r[16] for r in subset))

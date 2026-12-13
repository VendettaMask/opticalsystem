"""Independent scoring of local C# predictions. Run after predict-closure.py and ComparisonReplay."""
import csv, hashlib, json
from pathlib import Path
from mpmath import mp
mp.dps=80
here=Path(__file__).resolve().parent
read=lambda f:json.loads((here/f).read_bytes())
controls=read('native-closure.json')
native={(kind,r['flag' if kind=='detector' else 'angle'],r['step']):r
        for kind in ('detector','led') for r in controls[kind]}
ideal={(r['type'],r['case'],r['step']):r['predictions']['analytic']
       for r in read('closure-predictions.json') if r['inputs']=='prescribed'}
predicted={(r['kind'],r['key'],r['step']):r for r in read('csharp-predictions.json')}
assert native.keys()==ideal.keys()==predicted.keys() and len(predicted)==128
rows=[]
for key,r in predicted.items():
    observation=[s['intensity'] for s in native[key]['segments'][1:]]+[native[key]['power']]
    for channel in ('physical','comparison'):
        actual=r[channel]
        differences=[abs(mp.mpf(a)-b) for a,b in zip(actual,observation,strict=True)]
        independent=[abs(mp.mpf(a)-mp.mpf(b)) for a,b in zip(actual,ideal[key],strict=True)]
        rows.append(dict(kind=key[0],case=key[1],step=key[2],channel=channel,
            nativeFlightMaxW=float(max(differences[:-1])),nativeLiveW=float(differences[-1]),
            nativeMaxW=float(max(differences)),analyticMaxW=float(max(independent)),
            nativePass=max(differences)<=mp.mpf('1e-12'),analyticPass=max(independent)<=mp.mpf('1e-12')))
with (here/'csharp-dual.csv').open('w',encoding='utf8',newline='') as f:
    w=csv.DictWriter(f,fieldnames=rows[0]);w.writeheader();w.writerows(rows)
summary={'sha256':hashlib.sha256((here/'csharp-predictions.json').read_bytes()).hexdigest()}
for channel in ('physical','comparison'):
    summary[channel]={}
    for kind in ('detector','led','all'):
        group=[r for r in rows if r['channel']==channel and (kind=='all' or r['kind']==kind)]
        summary[channel][kind]=dict(n=len(group),nativePass=sum(r['nativePass'] for r in group),
            analyticPass=sum(r['analyticPass'] for r in group),
            maxNativeErrorW=max(r['nativeMaxW'] for r in group),maxPhysicalErrorW=max(r['analyticMaxW'] for r in group),
            worstNative=max(group,key=lambda r:r['nativeMaxW']))
    print(channel,summary[channel]['all'])
(here/'csharp-dual.json').write_text(json.dumps(summary,indent=2),encoding='utf8')
assert summary['physical']['all']['analyticPass']==summary['comparison']['all']['nativePass']==128

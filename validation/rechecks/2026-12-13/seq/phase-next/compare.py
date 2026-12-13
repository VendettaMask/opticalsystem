from pathlib import Path
import hashlib,json,csv,math
g=Path(__file__).resolve().parent
root=g.parents[4]
read=lambda path:json.loads(path.read_bytes())
digest=lambda path:hashlib.sha256(path.read_bytes()).hexdigest()
old=root/'validation/rechecks/2026-11-08/menu-frozen-close-disposition/equivalent-definitions-verification.json'
r=read(old)['rows']['954']
def original(ref):
    path=root/ref['path']
    assert digest(path)==ref['sha256'].lower()
    return read(path)
scan=original(r['frozenNativeData'])['dataSeries'][0]
controls=original(r['references'][0])['controls']
rule=r['originalPolicy']['Irradiance']
a,b=(read(g/(name+'.json'))['items'] for name in ['before','after'])
assert len(a)==len(b)==49
summary=dict(unchanged=[],controls=[],policy=rule)
for x,y in zip(a,b):
    assert x['id']==y['id'] and x['source']==y['source'] and 'error' not in x and 'error' not in y
    if x['id']!=954:
        assert x==y
        summary['unchanged'].append(x['id'])
        continue
    assert x['reopened'] and y['reopened'] and y['source'].lower()==r['nativeSource']['sha256']
    c=next(i for i in controls if i['density']==y['density'])
    p,q=x['data'],y['data']
    assert q['axis']==c['nativeRELI'] and q['physicalDegrees']==0 and q['plotDegrees']==1e-6
    summary['controls'].append(dict(density=y['density'],reference=c['nativeEFNO'],
        before=abs(p['efno'][0]-c['nativeEFNO']),after=abs(q['efno'][0]-c['nativeEFNO'])))
    if y['density']!=20:continue
    assert len(scan['x'])==len(scan['y'])==len(p['ri'])==len(q['ri'])==21
    assert max(abs(i-j) for i,j in zip(scan['x'],q['x']))<1e-20
    def errors(v,ref):
        diff=[abs(i-j) for i,j in zip(v,ref)]
        return dict(maximum=max(diff),mean=sum(diff)/len(diff),
            nrmse=math.sqrt(sum(i*i for i in diff)/len(diff))/max(map(abs,ref)),
            allWithinPointTolerance=all(i<=rule['absolute']+rule['relative']*abs(j) for i,j in zip(diff,ref)))
    for k,col in enumerate(('ri','efno')):
        ref=[v[k] for v in scan['y']]
        summary[col]=dict(beforeByIndex=errors(p[col],ref),afterOnNativeGrid=errors(q[col],ref))
    with (g/'954.csv').open('w',newline='') as file:
        w=csv.writer(file)
        w.writerow(['nativeDeg','oldDeg','newDeg','nativeRI','oldRI','newRI','nativeEFNO','oldEFNO','newEFNO'])
        w.writerows(zip(scan['x'],p['x'],q['x'],(v[0] for v in scan['y']),p['ri'],q['ri'],(v[1] for v in scan['y']),p['efno'],q['efno']))
assert len(summary['unchanged'])==45 and summary['ri']['afterOnNativeGrid']['allWithinPointTolerance']
summary['phase']=[]
for item in read(g/'native.json'):
    assert digest(g/'obj/inputs'/(item['name']+'.zmx'))==item['sha256']
    rays={(row['hy'],row['x'],row['y']):row for row in item['rays']}
    assert len(rays)==78
    def residual(k):
        ray=rays[k];chief=rays[k[0],0,0]
        return ray['OPTH']-chief['OPTH']-sum(chief['REA'+a]*(ray['REA'+b]-chief['REA'+b]) for a,b in [('A','X'),('B','Y')])
    peak=max(rays,key=lambda k:abs(residual(k)))
    summary['phase'].append(dict(name=item['name'],maximumMm=abs(residual(peak)),coordinates=peak,axisEdgeMm=residual((1,1,0))))
assert len(summary['phase'])==14
(g/'comparison.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
print(summary['ri'],summary['efno'])

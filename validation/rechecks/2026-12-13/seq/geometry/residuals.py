from pathlib import Path
import json,zipfile,hashlib
g=Path(__file__).resolve().parent
root=g.parents[4]
native=root/'validation/rechecks/2026-11-08'
read=lambda path:json.loads(path.read_bytes())
claims={}
for name in ('close','differences'):
    claims.update(read(native/f'menu-frozen-{name}-disposition/equivalent-definitions-verification.json')['rows'])
local=read(g/'residuals.json')
assert local['assembly']==read(g/'after.json')['assembly']
def checked(r):
    if 'archive' in r:
        data=zipfile.ZipFile(root/r['archive']).read(r['member'])
    else:data=(root/r['path']).read_bytes()
    assert hashlib.sha256(data).hexdigest()==r['sha256'].lower()
    return json.loads(data)
report={}
for key in ('125','847','954','2216','2220'):
    r=claims[key]
    cur=local[key]
    assert cur['source'].lower()==r['nativeSource']['sha256'] and cur['configuration']==r['configuration']
    frozen=checked(r['frozenNativeData'])
    refs=r['references']
    result=report[key]=dict(source=cur['source'],frozen=r['frozenNativeData']['sha256'],policy=r['originalPolicy'],scope=r['modeSpecificEquivalence'])
    if key in ('125','847'):
        def err(s):
            return {k: abs(cur['values'][k]-val) for k,val in s.items()}
        result['originalErrors']=err(frozen['scalars'])
        def control(s):
            for name,val in s.items():
                p=r['originalPolicy'][name]
                assert err(s)[name]<=p['absolute']+p['relative']*abs(val)
            return dict(reference=s,errors=err(s))
        if key=='125':
            ordinary=checked(refs[0])
            assert not ordinary['firstOrderReference']['realRayModeChanged']
            result['ordinaryIndex']=control(ordinary['scalars'])
        else:
            base=checked(refs[0])
            for j,name in enumerate(('frozen','fine'),1):
                points=base['originalNearAxisControls'][name]['points']
                model=checked(refs[j])['rows']
                for p in points:
                    m=next(line['value'] for line in model if line['input']['code']=='REAB' and line['input']['data2']==p['hy'] and line['input']['int1']==6)
                    assert m==p['outputDirectionCosine'] and p['entranceHeightMm']/m==p['focalLengthMm']
                a,b=points[:2]
                r2=(b['hy']/a['hy'])**2
                focus=(r2*a['focalLengthMm']-b['focalLengthMm'])/(r2-1)
                assert abs(focus-base['originalNearAxisControls'][name]['extrapolatedFocalLengthMm'])<1e-13
                result[name+'Rays']=control(dict(EffectiveFocalLength=focus,FNumber=focus/frozen['operands']['EPDI']))
    elif key=='954':
        f=frozen['dataSeries'][0]
        op=checked(refs[2])
        assert cur['values']['MaxFieldDegrees']==0 and len(cur['values']['RelativeIllumination'])==len(f['x'])==21
        assert f['x'][0]==0 and f['x'][-1]>0
        result['domainDegrees']=[0,f['x'][-1]]
        for code,metric in [('RELI','RelativeIllumination'),('EFNO','EffectiveFNumbers')]:
            ref=next(a['value'] for a in op if a['code']==code and a['density']==cur['values']['RayDensity'])
            val=cur['values'][metric]
            assert max(val)==min(val)
            result[code]=dict(nativeOperand=ref,current=val[0],absoluteError=abs(ref-val[0]),nativePlotAtZero=f['y'][0][0 if code=='RELI' else 1])
        assert result['RELI']['absoluteError']==0
    else:
        absolute=checked(refs[1])
        image=absolute['surfaces'][-1]['rays']
        assert len(image)==82
        delta=[];direct=[]
        for k,fan in enumerate(cur['fans']):
            raw=frozen['dataSeries'][k]
            assert len(fan['x'])==len(raw['x'])==41
            for i,x in enumerate(fan['x']):
                assert abs(x-raw['x'][i])<1e-14
                direct.append(abs(fan['y'][i]-raw['y'][i][0]))
                ray=image[(1-k)*41+i]
                assert not ray['error'] and not ray['vignette']
                dot=ray['l']*ray['x']+ray['m']*ray['y']+ray['n']*ray['z']
                reference=ray['opdWaves']+dot*1000/cur['wave']
                delta.append(abs(fan['y'][i]-reference))
        result.update(count=len(delta),frozenMaxWaves=max(direct),planeMaxWaves=max(delta))
        assert max(delta)<=r['originalPolicy']['WavefrontError']['absolute']
(g/'residual-errors.json').write_text(json.dumps(report,indent=2))

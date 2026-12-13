"""Revalidate all retained detector values, raw MFE preservation and paired ZRD ablations."""
from pathlib import Path
import gzip,json,hashlib,numpy as np
base=Path(__file__).resolve().parent
def load(name):return json.loads((base/(name+'.json')).read_text(encoding='utf-8'))
def detector(name,digest):
    data=gzip.decompress((base/(name+'.bin.gz')).read_bytes())
    assert hashlib.sha256(data).hexdigest()==digest.lower()
    a=np.frombuffer(data,dtype='<f8')
    assert np.isfinite(a).all()
    return a
def compare(a,b,nx):
    assert a.shape==b.shape
    diff=np.abs(a-b)
    idx=int(diff.argmax())
    return dict(nativeTotal=float(a.sum()),candidateTotal=float(b.sum()),difference=float(b.sum()-a.sum()),
        pixels=a.size,mae=float(diff.mean()),maxError=float(diff[idx]),maxPixelXY=[idx%nx,idx//nx],changed=int(np.count_nonzero(diff)))
out={}
native=load('native')
control=load('controls')
for name,r in native['cases'].items():
    assert r['initial']==r['after']
    sample=base.parents[3]/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/LightningTrace'/r['file']
    assert hashlib.sha256(sample.read_bytes()).hexdigest()==r['sha'].lower()==control['cases'][name]['sha'].lower()
    entry=out[name]=dict(file=r['file'],sourceSha=r['sha'],unit='W' if name=='demo' else 'lm',MFErows=r['initial']['operands'],comparisons={},controls={})
    saved={}; original={}
    for phase in ('original','edited','reopened'):
        label=f'{name}-{phase}'
        local=load('core-'+label); ref=r[phase]
        assert local['SourceSha256'].lower()==r['sha'].lower()
        assert ref['configured']==local['rays']==local['TotalBranchCount']
        assert ref['success'] and ref['errors']==0 and not any(ref[x]for x in ('scatter','split','polar'))
        assert local['PixelsX']==ref['nx'] and local['PixelsY']==ref['ny'] and local['width']==2*ref['halfWidth']
        assert all(m['faces']>0 for m in local['counts']) and len(local['counts'])==r['initial']['objects']
        a=detector('native-'+label,ref['sha']);b=detector('core-'+label,local['hash'])
        assert len(a)==ref['nx']*ref['ny']
        values=entry['comparisons'][phase]=compare(a,b,ref['nx'])
        values.update(rays=local['TotalBranchCount'],closure=local['EnergyBalance']['SourcePowerWatts']-local['EnergyBalance']['AccountedPowerWatts'])
        saved[phase]=local
        original[phase]=a
    assert saved['original']['geometry']!=saved['edited']['geometry']
    assert saved['original']['hash']!=saved['edited']['hash']
    assert saved['edited']==saved['reopened']
    entry['nativeEditedVsReopened']=compare(original['edited'],original['reopened'],ref['nx'])
    entry['editedAndReopenedIdentical']=True
    for wl,rows in control['cases'][name]['groups'].items():
        one=f'controls/{name}-{wl}-base'
        rays=load(one+'-rays')['rays']; assert len(rays)==64
        for variant,row in rows.items():
            if variant=='base':continue
            other=f'controls/{name}-{wl}-{variant}'
            assert rays==load(other+'-rays')['rays']
            pair=entry['controls'][f'{wl}-{variant}']=dict(wlNm=rays[0]['ray']['wlUM']*1000,rays=len(rays),identicalZrdSegments=sum(len(r['segments'])for r in rays))
            if 'full'in row and row['full']:
                a=detector(one,rows['base']['full']['sha'])
                b=detector(other,row['full']['sha'])
                pair['full']=compare(a,b,row['full']['nx'])
for group in load('paired'):
    name,wl=group['key'].split('-')
    rays=group['rays']
    assert len(rays)==64 and all(r['what']==r['zemax'] and r['hit']==r['detected'] for r in rays)
    out[name].setdefault('pairedRays',{})[wl]=dict(count=len(rays),hits=sum(r['hit']for r in rays),
        surfaces=sum(len(r['what'])for r in rays),
        **{key:max(r[key] or 0 for r in rays)for key in ('max','dir','maxLength','maxOpl','sensorDelta')})
(base/'comparison.json').write_text(json.dumps(out,indent=2),encoding='utf-8')
print('All original file and detector hashes verified. Both post-edit reloads match in every recorded field.')

"""Independent replay. Native values only enter here, never in the C# calculation."""
import numpy as np
from pathlib import Path
import json, csv, hashlib
H=Path(__file__).resolve().parent
G=H.parent/'geometry'
def read(p):return json.loads(p.read_bytes())
def write(name,columns,rows):
    with (H/name).open('w',newline='') as f:
        w=csv.writer(f);w.writerow(columns.split());w.writerows(rows)
cases={c['id']:c for c in read(G/'inputs.json') if c['mode']==1}
runs=read(H/'local.json')
assert sorted(cases)==sorted(row['id'] for row in runs)
results=[]
for row in runs:
    i=row['id']
    p=cases[i]['policy']
    file=G/f'obj/{i}-1.json'
    assert hashlib.sha256(file.read_bytes()).hexdigest()==cases[i]['native']
    refs=read(file)['dataSeries']
    assert len(refs)==len(row['values'])==2
    for axis,ref,local in zip('TS',refs,row['values']):
        y=np.array(ref['y'],float)[:,0]
        assert len(y)==41 and np.max(abs(np.array(ref['x'])-np.array(local['x'])))<1e-14
        def assess(key):
            delta=abs(np.array(local[key],float)-y)
            assert len(delta)==41 and np.all(np.isfinite(delta))
            nrmse=np.sqrt(np.mean(delta**2))/max(p['absolute'],np.max(abs(y)))
            point=np.all(delta<=p['absolute']+abs(y)*p['relative'])
            verdict='Pass' if point or nrmse<=p['nrmse'] else 'Close' if nrmse<=p['closeNrmse'] else 'Difference'
            return [verdict,np.max(delta),np.mean(delta),nrmse,point]
        a=assess('physical')
        b=assess('radial')
        print(i,axis,a[0],a[1],b[0],b[1],b[4],local['convergenceWaves'])
        assert b[0]=='Pass'
        results.append([i,axis,len(y),*a,*b,local['convergenceWaves']])
write('fans.csv','row axis count physicalStatus physicalMax physicalMean physicalNrmse physicalPointwise radialStatus radialMax radialMean radialNrmse radialPointwise maxRefinementWaves',results)
paths=read(H/'paths.json')
evidence=[]
for path in paths:
    h=path['hy']*27
    v=np.array(path['points'])
    p=v[:,:2]
    delta=p-p[0]
    radius=np.linalg.norm(delta,axis=1)
    direction=delta[-1]/radius[-1]
    incident=p-[0,h]
    length=np.sqrt(100**2+(incident**2).sum(axis=1))
    outgoing=np.array([0.,-h])/np.hypot(100,h)
    native=(v[-1,2]-v[0,2])-outgoing@delta[-1]
    component=(incident/length[:,None])@direction
    integral=lambda step:np.trapz(component[::step],radius[::step])
    radial=(length[-1]-length[0])-(4*integral(1)-integral(2))/3
    evidence.append([path['hy'],path['px'],path['py'],len(v),native*1e6,radial*1e6,(radial-native)*1e6])
write('path-error.csv','Hy Px Py samples nativeMinusPhysicalNm radialMinusPhysicalNm residualNm',evidence)
print('Maximum path residual nm',max(abs(r[-1]) for r in evidence))
controls=[]
for name,run in read(H/'native.json').items():
    first=np.array([[v['first'] for v in f['rays']] for f in run['fields']])
    last=np.array([[v['final'] for v in f['rays']] for f in run['fields']])
    if name=='source':u=first;z=last
    error=first[:,:,6]-first[:,0:1,6]-np.sum((first[:,:,:3]-first[:,0:1,:3])*first[:,0:1,3:6],axis=2)
    controls.append([name,run['aim'],run['mode'],run['stop'],error.size,abs(first[:,:,:6]-u[:,:,:6]).max(),abs(last[:,:,:6]-z[:,:,:6]).max(),abs(last[:,:,6]-first[:,:,6]-(z[:,:,6]-u[:,:,6])).max(),abs(error).max()*1e6])
write('controls.csv','variant aim mode stop rays maxS1XYZLMN maxImageXYZLMN maxDownstreamMm maxS1DefectNm',controls)


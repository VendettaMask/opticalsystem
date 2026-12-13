"""Offline controls only. No lower-precision values enter product traces or scoring."""
from compare import *
import math,struct
from pathlib import Path
p=Path.home()/'Documents/Zemax/Glasscat/SCHOTT.AGF'
raw=p.read_bytes()
agf=raw.decode('utf16' if raw[:2]==b'\xff\xfe' else 'latin1')
def single(value):
    return struct.unpack('f',struct.pack('f',value))[0]
def transmission(material,wave,transform):
    material=next(s for s in agf.split('NM ') if s.startswith(material+' '))
    table=[tuple(transform(float(x))for x in v.split()[1:4])for v in material.splitlines() if v.startswith('IT ')]
    lo,hi=next((x,y)for x,y in zip(table,table[1:])if x[0]<wave<y[0])
    assert lo[2]==hi[2]==25
    return lo[1]+(hi[1]-lo[1])*(wave-lo[0])/(hi[0]-lo[0])
report=dict(agfSha=hashlib.sha256(raw).hexdigest(),controls={})
# Pick a direct, normally incident order when present. Use the equal-media centre split for the prism.
for i,j,ratio in [(17,6,.19),(14,2,.5),(83,3,.5)]:
    rows=load(i)['original']['zrd']['first']
    material=cases[i]['objects'][1]['pose'][6]
    wave=rows[0][18]
    child=rows[j]
    parent=rows[child[6]]
    path=math.dist(parent[12:15],child[12:15])
    if i==17:assert child[15:18]==[0.,0.,1.]
    native=(child[22]/(parent[22]*ratio))**(25/path)
    control=dict(material=material,lambdaMicrons=wave,distance=path,raySegment=j,incident=parent[22],relativePower=ratio,native=child[22],
                recoveredTau25=native)
    for key,t in [('AGF',float),('roundedNodeHypothesisOnly',single)]:
        tau=transmission(material,wave,t)
        power=parent[22]*ratio*tau**(path/25)
        control[key]=dict(tau25=tau,differenceTau25=tau-native,power=power,powerError=power-child[22])
    report['controls'][i]=control
# For 1000 Sobol launches the elementary bins are 1/1024. Check the original coordinates against the exact disk CDF.
def residual(rows):
    x,y=(rows['values'][rows['ids'][:,1]==5,:2]/5).T
    chord=np.sqrt(1-x*x)
    u=.5+(np.arcsin(x)+x*chord)/np.pi
    v=.5+y/(2*chord)
    uv=np.column_stack([u,v])
    q=np.rint(uv*1024)
    error=np.abs(uv-q/1024).max(axis=0)
    assert len(q)==len(np.unique(q,axis=0))==1000
    return dict(uxMax=float(error[0]),vyMax=float(error[1])),set(map(tuple,q))
r,a=residual(read('a',8,'original')[0])
s,n=residual(read('n',8,'original')[0])
report['ellipse']=dict(local=r,native=s,binsIdentical=a==n)
(base/'physics.json').write_text(json.dumps(report,indent=2))
print(json.dumps(report,indent=2))


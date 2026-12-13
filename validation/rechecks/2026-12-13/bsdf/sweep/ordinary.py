from pathlib import Path
import numpy as np,json,math,hashlib
here=Path(__file__).resolve().parent
r=here.parent
native=json.loads((r/"native.json").read_bytes())
core=json.loads((r/"pre-projection-core.json").read_bytes())
a=np.array(native['records'][0]['detectors'][0]['grid'])
b=np.array(list(core['Detectors'][0]['PowerByWavelength'].values())[0]).reshape((200,200))
info=json.loads((here/"integrals.json").read_bytes())
catalog=Path.home()/'Documents/Zemax/ScatterData/BrownVinyl.bsdf'
assert hashlib.sha256(catalog.read_bytes()).hexdigest()==native['catalogSha256']
lines=catalog.read_text().splitlines()
az=np.array(list(map(float,lines[11].split())))
rad=np.array(list(map(float,lines[13].split())))
table=np.array([list(map(float,line.split())) for line in lines[78:97]])
y,x=np.indices((200,200));dx=(x-99.5)*.05;dz=(99.5-y)*.05+10-2-10/np.sqrt(3)
def angular(dx,dz):
 d=np.sqrt(1+dx*dx+dz*dz)
 ct=(np.sqrt(.75)+.5*dz)/d
 p=np.degrees(np.arctan2(abs(dx),.5-np.sqrt(.75)*dz))
 t=np.degrees(np.arccos(ct))
 return 1/d,t,p
m,t,p=angular(dx,dz)
def F(t,p,kind):
 i=np.searchsorted(rad,t,side='right').clip(1,len(rad)-1)
 j=np.searchsorted(az,p,side='right').clip(1,len(az)-1)
 u=np.clip((t-rad[i-1])/(rad[i]-rad[i-1]),0,1)
 v=(p-az[j-1])/(az[j]-az[j-1])
 if kind=='nearest':u=(u>.5)*1.;v=(v>.5)*1.
 if kind=='cos':
  cr=np.cos(np.radians(rad))
  u=np.clip((np.cos(np.radians(t))-cr[i-1])/(cr[i]-cr[i-1]),0,1)
 return (1-u)*((1-v)*table[j-1,i-1]+v*table[j,i-1])+u*((1-v)*table[j-1,i]+v*table[j,i])

import cmath
c=math.sqrt(.75)
z=complex(.7,7);q=cmath.sqrt(z*z-.25)
rs=abs((c-q)/(c+q))**2;rp=abs((z*z*c-q)/(z*z*c+q))**2
R=(rs+rp)*.5
T=float(lines[77].split()[1])
total=T*R
N=native['records'][0]['rays']
children=len(native['records'][1]['segments'])-2
assert N==1000000 and children==5 and a.shape==b.shape==(200,200)
assert abs(a.sum()-native['records'][0]['detectors'][0]['power'])<1e-10
assert abs(b.sum()-core['Detectors'][0]['TotalPowerWatts'])<1e-10
h=core['EnergyBalance']
assert h['TruncatedPowerWatts']==0
unit=total/(N*children)
def stderr(power,independent):
    # Random s/p fraction q can vary between 0 and 1 for each primary.
    # Variance of R(q) <= (Rs-Rp)^2/4. Children share R.
    p=power/total
    var=T*T*(rs-rp)**2/4
    k=children if independent else 1
    return math.sqrt((p*p*var+p*(1-p)*(total*total+var)/k)/N)
sd=math.hypot(stderr(a.sum(),True),stderr(b.sum(),True))
bound=math.hypot(stderr(a.sum(),False),stderr(b.sum(),False))
out=dict(files={path.name:hashlib.sha256(path.read_bytes()).hexdigest() for path in [r/'native.json',r/'pre-projection-core.json',catalog]},
    sourceRays=N,branchesPerSource=children,singleZrdTis=info['singleRayTIS'],declaredTis=T,
    Rs=rs,Rp=rp,R=R,unpolarizedScatterWatts=total,coreDetectorPlusEscapedWatts=h['DetectorPowerWatts']+h['EscapedPowerWatts'],
    nativeDetector=a.sum(),coreDetector=b.sum(),delta=b.sum()-a.sum(),nativeImpliedEscape=total-a.sum(),coreImpliedEscape=total-b.sum(),
    nominalChildWatts=unit,combinedSigmaIndependent=sd,combinedSigmaPrimaryClusters=bound,
    nominalSigmaCount=(b.sum()-a.sum())/sd,clusterSigmaCount=(b.sum()-a.sum())/bound,
    support=[],models=[])
# Minimum angle attained anywhere within one cell occurs at smallest |x|
# and z nearest to (1+x²)/(2c) for the present sensor geometry.
left=np.maximum(abs(dx)-.025,0)
ztop=np.clip(.5*(1+left*left)/c,dz-.025,dz+.025)
tmin=angular(left,ztop)[1]
for label,data in [('native',a),('core',b)]:
    row,col=np.unravel_index((tmin*(data>0)).argmax(),data.shape)
    out['support'].append(dict(label=label,outermost=[int(col),int(row)],minDegreesInOutermost=tmin[row,col],thresholds=[
        dict(aboveDeg=t0,poweredCells=int(np.count_nonzero(data[tmin>t0])),powerWatts=float(data[tmin>t0].sum())) for t0 in (80,80.5,80.8,81)]))
tr=np.radians(rad);pr=np.radians(az)
nodeM=np.maximum(c*np.cos(tr)[None,:]+.5*np.sin(tr)[None,:]*np.cos(pr)[:,None],0)
# Each integral integrates the radial variable analytically. Midpoints integrate azimuth.
def trial(mode,project,edge,detector,n):
    source=table*nodeM if project else table
    limit=math.radians(80 if edge=='80' else 81 if edge!='80.5' else 80.5)
    result=0.
    for j,(p0,p1) in enumerate(zip(pr[:-1],pr[1:])):
        alpha=(np.arange(n)+.5)/n
        phi=p0+alpha*(p1-p0)
        cp=np.cos(phi)
        top=np.minimum(limit,np.arctan2(c,-.5*cp))
        if detector:
            top=np.minimum(top,np.arctan2(5*c,np.sin(phi)-2.5*cp))
            zmax=15-(2+10/math.sqrt(3))
            top=np.minimum(top,np.arctan2(zmax*c-.5,-(c+.5*zmax)*cp))
            # The minimum z/m at θ<=81° is tan(30-81), above the opposite edge.
        def I0(x):
            if project:return -np.cos(x)
            return c*np.sin(x)**2/2+cp*(x/4-np.sin(2*x)/8)
        def I1(x):
            if mode=='cos':
                if project:return np.sin(x)**2/2
                return -c*np.cos(x)**3/3+cp*np.sin(x)**3/6
            if project:return np.sin(x)-x*np.cos(x)
            return c*(-x*np.cos(2*x)/4+np.sin(2*x)/8)+cp*(x*x/8-x*np.sin(2*x)/8-np.cos(2*x)/16)
        def f(i):return source[j,i]+alpha*(source[j+1,i]-source[j,i])
        for i,t0 in enumerate(tr):
            if t0>=limit:break
            tail=i+1==len(tr)
            t1=limit if tail else tr[i+1]
            x=np.clip(top,t0,t1)
            w=I0(x)-I0(t0)
            if tail:
                f0=f(i)
                if edge=='ramp':
                    # linearly taper the last projected node to 0 at +1°
                    assert project
                    piece=f0*(w-((np.sin(x)-x*np.cos(x))-(np.sin(t0)-t0*np.cos(t0))-t0*w)/(t1-t0))
                else:piece=f0*w*(.5 if edge=='half' else 1.)
            else:
                x0,x1=(np.cos(t0),np.cos(t1)) if mode=='cos' else (t0,t1)
                piece=f(i)*w+(f(i+1)-f(i))/(x1-x0)*(I1(x)-I1(t0)-x0*w)
            result+=piece.sum()*(p1-p0)/n
    return float(result*2.)
for project,edge in [(False,'80'),(False,'80.5'),(True,'80'),(True,'80.5'),(True,'81'),(True,'ramp'),(True,'half')]:
 for mode in ['linear','cos']:
    estimates=[]
    for n in [512,2048]:
        hemi=trial(mode,project,edge,False,n)
        det=trial(mode,project,edge,True,n)
        estimates.append(total*det/hemi)
    watts=estimates[-1]
    row=dict(interpolation=mode,projectAtNode=project,edge=edge,hemisphere=hemi,detector=det,
        predictedWatts=watts,deltaFromNative=watts-a.sum(),quadratureChange=watts-estimates[0])
    out['models'].append(row)
# Interior comparison includes all cells inside theta<78° and m<0.25.
# This independent diagnostic tests grazing-angle distributions only.
clip=(m<.25)&(t<78)
modelRegion=np.zeros((2,2,clip.sum()))
for xi in range(8):
 for zi in range(8):
    mi,ti,pi=angular(dx[clip]+((xi+.5)/8-.5)*.05,dz[clip]+((zi+.5)/8-.5)*.05)
    for proj in [False,True]:
        orig=table
        if proj:table=orig*nodeM
        for k,kind in enumerate(['linear','cos']):
            modelRegion[int(proj),k]+=F(ti,pi,kind)*mi**(3 if proj else 4)*.0025/64
        table=orig
out['grazingDiagnostic']=dict(cells=int(clip.sum()),nativePower=a[clip].sum(),corePower=b[clip].sum())
for row in out['models']:
    pred=modelRegion[int(row['projectAtNode']),int(row['interpolation']=='cos')]*total/row['hemisphere']
    row.update(grazingPower=pred.sum(),grazingPearson=float(np.sum((pred-a[clip])**2/np.maximum(pred*unit,1e-25))))
print({k:v for k,v in out.items() if k!='models'})
for row in out['models']:print(row['interpolation'],row['projectAtNode'],row['edge'],row['predictedWatts'],row['deltaFromNative'],row['grazingPearson'])
tmax=np.maximum(angular(abs(dx)+.025,dz-.025)[1],angular(abs(dx)+.025,dz+.025)[1])
edge=(tmax>=79)&(tmin<=81)
out['tailDiagnostic']=dict(cells=int(edge.sum()),nativePower=a[edge].sum(),corePower=b[edge].sum())
estimate=np.zeros((5,edge.sum()))
n=48
for xi in range(n):
 for zi in range(n):
    mi,ti,pi=angular(dx[edge]+((xi+.5)/n-.5)*.05,dz[edge]+((zi+.5)/n-.5)*.05)
    save=table
    table=save*nodeM
    flux=F(ti,pi,'cos')*mi**3*.0025/(n*n)
    table=save
    for k,g in enumerate([ti<80,ti<80.5,ti<81,np.clip(81-ti,0,1),.5*(ti<80)+.5*(ti<81)]):
        estimate[k]+=flux*g
for row in out['models']:
    if not row['projectAtNode'] or row['interpolation']!='cos':continue
    pred=estimate[['80','80.5','81','ramp','half'].index(row['edge'])]*total/row['hemisphere']
    obs=a[edge]
    row.update(edgePower=pred.sum(),edgeUnsupportedWatts=obs[pred==0].sum(),edgeL1=float(abs(pred-obs).sum()),
        edgeFreemanTukey=float(np.sum((np.sqrt(pred)-np.sqrt(obs))**2*4/unit)))
    print(row['edge'],pred.sum(),obs.sum(),row['edgeL1'],row['edgeFreemanTukey'])
(here/'ordinary.json').write_text(json.dumps(out,indent=2))

"""Full precision launch and sensor comparison. Does not feed native data into the local trace."""
import gzip,json,hashlib
from pathlib import Path
import numpy as np
from scipy.interpolate import CubicSpline

here=Path(__file__).resolve().parent
audit=here.parent/'nsc-audit'
asset=here.parents[3]/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Objects/Sources/IESNA/Projector.ies'
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def read(p):return json.load(gzip.open(p))
def sensor(document,stage):return document[stage]['detectors']['2']
def grid(document,stage):return np.array(sensor(document,stage)['pixels'])
meta=json.loads((here/'original.json').read_text())
record=here/'bin/original.bin'
local=here/'bin/launch.dat'
assert sha(asset)==meta['asset'] and sha(record)==meta['launchSha']
native=read(audit/'native-103.json.gz')
previous=read(audit/'app-103.json.gz')
current=read(here/'app-103.json.gz')
assert {r['sha'].lower() for r in (native,current,previous)}=={meta['sha']}
assert current['traceEqual'] and current['layoutEqual'] and current['undoRedo']
assert current['edited']==current['reopened'] and current['editedLayout']==current['reopenedLayout']
data=np.fromstring(asset.read_text().split('TILT=NONE')[1].replace(',',' '),sep=' ')
nv,nh,kind=map(int,data[3:6])
assert kind==3
knots=data[13:13+nv]
meridians=data[13+nv:13+nv+nh]
table=data[13+nv+nh:].reshape(nh,nv)*data[2]
z=table*np.cos(np.deg2rad(knots))
def integrate(angles,density):
    return np.concatenate([np.zeros((*density.shape[:-1],1)),np.cumsum(np.diff(angles)*.5*(density[...,1:]+density[...,:-1]),axis=-1)],axis=-1)
P=integrate(knots,z)
m=P[:,-1]
cum=integrate(meridians,m)
cum/=cum[-1]
horizontal=CubicSpline(meridians,cum,bc_type='natural')
elevation=CubicSpline(knots,P,axis=1,bc_type='natural')
def conditional(row,y):
    low=np.searchsorted(knots,y,side='right')-1
    d=y-knots[low]
    c=elevation.c[:,low,row]
    return ((c[0]*d+c[1])*d+c[2])*d+c[3]
def coordinates(d):
    return np.rad2deg(np.arctan2(d[:,0],d[:,2])),np.rad2deg(np.arcsin(d[:,1]))
def invert(x,y):
    u=horizontal(x)
    lo=np.searchsorted(meridians,x,side='right')-1
    # For outer zero plateaus the native conditional uses the nearest lit
    # meridian. This only identifies the native outliers, never a local ray.
    nonzero=np.flatnonzero(m>0)
    assert np.all(np.diff(nonzero)==1)
    low=np.clip(lo,nonzero.min(),nonzero.max()-1)
    f=np.clip((x-meridians[low])/(meridians[low+1]-meridians[low]),0,1)
    t=.5-.5*np.cos(np.pi*f)
    v=((1-t)*conditional(low,y)+t*conditional(low+1,y))/((1-t)*m[low]+t*m[low+1])
    return u,v,(m[lo]==0)&(m[lo+1]==0)
def projection(d,translation):
    dx=(5000*d[:,0]/d[:,2]-translation)/30+50
    dy=(5000*d[:,1]/d[:,2])/20+50
    x=np.ceil(dx).astype(int)-1;y=np.ceil(dy).astype(int)-1
    hit=(x>=0)&(x<100)&(y>=0)&(y<100)
    return x,y,hit,np.bincount((100*y+x)[hit],minlength=10000)
a=np.fromfile(record,'<f8').reshape(-1,4)
b=np.fromfile(local,'<f8').reshape(-1,5)
assert a.shape[0]==b.shape[0]==1_000_000 and np.all(a[:,3]==1e-6)
# The ZRD stream is worker-ordered. Sort each set independently by azimuth.
# Check both independently reconstructed probability coordinates for every pair.
a=a[np.argsort(coordinates(a)[0])]
b=b[np.argsort(b[:,3])]
x,y=coordinates(a);xx,yy=coordinates(b)
assert (np.diff(xx)>=0).all() and (np.diff(b[:,3])>0).all()
su,sv,out=invert(x,y)
lu,lv,bad=invert(xx,yy)
assert not bad.any()
def maximum(a):return float(np.max(np.abs(a)))
def metric(d,r):
    err=grid(d,r)-grid(native,r)
    return dict(power=sensor(d,r)['power'],delta=float(err.sum()),mae=float(np.abs(err).mean()),peak=maximum(err),
        cellsChanged=int(np.count_nonzero(np.rint(err*1e6))))
summary=dict(source=meta,localHash=sha(local),builds=current['builds'],nativeZeroIntervals=int(out.sum()),
             localZeroIntervals=int(bad.sum()),count=len(out),nativeResidualUV=[maximum(su-b[:,3]),maximum(sv-b[:,4])],
             localResidualUV=[maximum(lu-b[:,3]),maximum(lv-b[:,4])],
             litMaxDegrees=[maximum((x-xx)[~out]),maximum((y-yy)[~out])],stages={})
for stage in ('original','edited','reopened'):
    offset=current[stage]['x']
    assert offset==native[stage]['x']==previous[stage]['x']
    xi,yi,ni,nhits=projection(a,offset)
    xj,yj,lj,lhits=projection(b,offset)
    assert np.array_equal(nhits,np.rint(grid(native,stage)*1e6))
    assert np.array_equal(lhits,np.rint(grid(current,stage)*1e6))
    mismatch=(xi!=xj)|(yi!=yj)|(ni!=lj)
    assert not np.any(mismatch&~out)
    summary['stages'][stage]=dict(x=offset,native=sensor(native,stage)['power'],
         before=metric(previous,stage),after=metric(current,stage),
         fullGridReconstructed=True,litDisagreements=int((mismatch&~out).sum()),
         nativeOutlierMisses=int((out&~ni).sum()),localCorrespondingMisses=int((out&~lj).sum()),
         budget=current[stage]['EnergyBalance'])
    print(stage,summary['stages'][stage],flush=True)
summary['layoutEqual']=current['layoutEqual']
summary['traceEqual']=current['traceEqual']
print(summary['nativeResidualUV'],summary['localResidualUV'])
(here/'summary.json').write_text(json.dumps(summary,indent=2)+'\n')

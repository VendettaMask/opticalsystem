"""Every launched analysis ray contributes. Use full precision unmodified detector values."""
import gzip,collections
from inventory import *
import numpy as np
from scipy.spatial import cKDTree
from scipy.optimize import linear_sum_assignment

def load(i,app=False,folder=base):return json.load(gzip.open(folder/(('app-' if app else 'native-')+str(i)+'.json.gz')))
frames=np.dtype([('ids','<i4',(2,)),('values','<f8',(10,))])
def read(which,i,stage):
    path=base/'temp'/f'{which}-{i}{stage}.dat'
    assert path.stat().st_size%frames.itemsize==0
    rows=np.fromfile(path,dtype=frames)
    return rows,hashlib.sha256(rows).hexdigest()
def deltas(a,b):
    diff=np.abs(np.asarray(a)-np.asarray(b))
    return dict(peak=float(diff.max(initial=0.)),mean=float(diff.mean())if diff.size else 0.)
def peak(v):return float(np.max(np.linalg.norm(v,axis=-1),initial=0.))
def align(i,a,b):
    if len(a)==0:return a,b
    if i==14:
        # Each launch has 30 ordered-pupil diffraction traces. Pair origins first, then detector Y.
        a,b=[d.reshape(-1,30,10)for d in (a,b)]
        assert all((d[:,:,:3]==d[:,:1,:3]).all() for d in (a,b))
        dist,idx=cKDTree(b[:,0,:3]).query(a[:,0,:3])
        assert len(set(idx))==len(b)
        a,b=[np.take_along_axis(d,d[:,:,4].argsort(axis=1)[:,:,None],axis=1).reshape(-1,10)for d in(a,b[idx])]
    elif i in (7,8):
        dist,idx=cKDTree(b[:,:3]).query(a[:,:3])
        assert len(set(idx))==len(b)
        b=b[idx]
    else:
        # Coincident launch and detector ID. Use XYZ + LMN, never power, to resolve separate paths.
        q=a[:,None,3:9]-b[None,:,3:9]
        r,c=linear_sum_assignment((q*q).sum(axis=2))
        a,b=a[r],b[c]
    return a,b
def pairs(i,app,native,key):
    a,b=[v[v['ids'][:,1]==int(key)]for v in (app,native)]
    assert len(a)==len(b)
    matches=[]
    for src in np.union1d(a['ids'][:,0],b['ids'][:,0]):
        x,y=[d['values'][d['ids'][:,0]==src]for d in (a,b)]
        assert len(x)==len(y)
        x,y=align(i,x,y)
        diff=x-y
        matches.append(dict(source=int(src),hits=len(x),launchMm=peak(diff[:,:3]),positionMm=peak(diff[:,3:6]),
                     direction=peak(diff[:,6:9]),power=peak(diff[:,9:10]),maxPosAt=x[np.argmax(np.linalg.norm(diff[:,3:6],axis=1))].tolist(),
                     nativeAt=y[np.argmax(np.linalg.norm(diff[:,3:6],axis=1))].tolist()))
    return matches
def run(i):
    app,native=load(i,True),load(i)
    assert app['sha']==cases[i]['sha']==native['sha'].upper()==native['sampleSha'].upper()
    assert app['undoRedo']and app['layoutEqual']and app['traceEqual']
    assert app['layout']['geometry']!=app['editedLayout']['geometry']
    assert all({s['SurfaceNumber']for s in app[k]['surfaces'] if s['faces']>0}==set(range(1,len(cases[i]['objects'])+1))for k in ('layout','editedLayout','reopenedLayout'))
    report=dict(file=cases[i]['file'],sha=app['sha'],target=target(cases[i]),x=cases[i]['afterX'],allObjectsMeshed=True,traceAndLayoutReopenEqual=True,
            nativeRepeatedLaunchSet=native['original']['zrd']['unorderedSource']==native['repeat']['zrd']['unorderedSource'],
            nativeReopenLaunchSet=native['edited']['zrd']['unorderedSource']==native['reopened']['zrd']['unorderedSource'],stages={})
    for stage in ('original','edited','reopened'):
        a,n=app[stage],native[stage]
        assert a['x']==n['x']==(cases[i]['beforeX']if stage=='original'else cases[i]['afterX'])
        z=n['zrd'];w=a['EnergyBalance']
        assert n['success'] and not n['ignoreErrors'] and z['rays']==n['analysis']==a['expected']==a['rays']
        appdata,appsha=read('a',i,stage);natdata,natsha=read('n',i,stage)
        st=dict(rays=z['rays'],nativeSegmentsInclLaunch=z['segments'],appSegmentsInclHistory=a['segments'],appEmittedBranches=a['branches'],
                nativeDead=n['dead'],nativeErrorFlags=sum(num for key,num in z['statuses'].items()if int(key)&256),nativeThreshold=n['threshold'],
                nativeEscapeCount=z['hits'].get('0/0',0),nativeEscapePower=z['facePower'].get('0/0',0),appTermination=a['termination'],
                appBalance=w,appImpactSha=appsha,nativeImpactSha=natsha,detectors={})
        assert set(a['detectors'])==set(n['detectors'])
        count=0
        for key,det in a['detectors'].items():
            ref=n['detectors'][key]
            compare=native['repeat'if stage=='original'else ('reopened'if stage=='edited'else 'edited')]['detectors'][key]
            assert (ref['rows'],ref['cols'])==(det['rows'],det['cols'])
            assert z['hits'].get(key+'/0',0)==det['hits']
            pair=pairs(i,appdata,natdata,key)
            assert sum(q['hits'] for q in pair)==det['hits']
            count+=det['hits']
            st['detectors'][key]=dict(hits=det['hits'],size=[ref['rows'],ref['cols']],watts=det['power'],nativeWatts=ref['power'],
               deltaWatts=det['power']-ref['power'],pixels=deltas(det['pixels'],ref['pixels']),nativeRepeatPixels=deltas(compare['pixels'],ref['pixels']),
               nativeRepeatDeltaWatts=compare['power']-ref['power'],pairs=pair)
        assert len(appdata)==len(natdata)==count
        report['stages'][stage]=st
        d=list(st['detectors'].values())
        def high(name):return max((g[name]for f in d for g in f['pairs']),default=0)
        print(i,stage,'hits',count,'total, peak, repeat peak, launch, position, direction, ray power',
              *['%.5g'%v for v in [max(abs(f['deltaWatts'])for f in d),max(f['pixels']['peak']for f in d),max(f['nativeRepeatPixels']['peak']for f in d),high('launchMm'),high('positionMm'),high('direction'),high('power')]],flush=True)
    assert report['stages']['edited']['appImpactSha']==report['stages']['reopened']['appImpactSha']
    return report

if __name__=='__main__':
    results={i:run(i)for i in selected}
    (base/'analysis.json').write_text(json.dumps(results,indent=2,ensure_ascii=False),encoding='utf-8')


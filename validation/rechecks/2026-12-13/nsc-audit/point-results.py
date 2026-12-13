"""Compare original-count end-to-end grids with the same strict reference for each version."""
from compare import *
output={}
for i in [6,106]:
    native=load(i);before=load(i,True);after=load(i,True,base/'post')
    assert before['sha']==after['sha']==native['sha'].upper()
    assert after['layoutEqual']and after['traceEqual']and after['undoRedo']
    assert before['builds']['Core']!=after['builds']['Core']
    details=dict(file=after['file'],beforeBuilds=before['builds'],afterBuilds=after['builds'],sha=after['sha'],stages={})
    for stage in ['original','edited','reopened']:
        a,b,n=before[stage],after[stage],native[stage]
        assert n['success'] and not n['dead']and not n['ignoreErrors']
        assert a['rays']==b['rays']==n['analysis']and a['x']==b['x']==n['x']
        states=details['stages'][stage]={}
        for j,c in n['detectors'].items():
            rec=states[j]=dict(ref=c['power'],pixels=len(c['pixels']),rays=n['analysis'])
            for key,r in [('before',a),('after',b)]:
                d=r['detectors'][j]
                assert len(d['pixels'])==rec['pixels']
                diff=np.abs(np.asarray(d['pixels'])-np.asarray(c['pixels']))
                rec[key]=dict(hitCount=d['hits'],total=d['power'],bias=d['power']-c['power'],peak=float(diff.max()),
                              mae=float(diff.mean()),above1e12W=int((diff>1e-12).sum()))
            if i==106 and j=='2':
                # The added photometric diagnostic is null in the updated harness for radiometric data.
                assert b['detectors'][j].get('lumens')is None
                assert all(b['detectors'][j][k]==value for k,value in a['detectors'][j].items())
            assert rec['before']['mae']>=rec['after']['mae']and rec['before']['peak']>=rec['after']['peak']
            print(i,stage,j,rec['before']['mae'],rec['after']['mae'],rec['before']['peak'],rec['after']['peak'],rec['after']['bias'])
    output[i]=details
(base/'point-results.json').write_text(json.dumps(output,indent=2,ensure_ascii=False),encoding='utf8')

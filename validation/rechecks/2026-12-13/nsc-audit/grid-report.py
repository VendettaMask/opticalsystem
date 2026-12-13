"""Full-count, detector-only NSC comparisons. Never treat a partial run as a success."""
from grids import *
import numpy as np
from collections import Counter
def summary(row):
    return {k:v for k,v in row.items() if k not in ('first','detectors','events','facePower')}
def detector(d):
    return {k:v for k,v in d.items()if k not in ('pixels','lumens')}
def read(name,i):
    path=base/f'{name}-{i}.json.gz'
    if not path.exists():return None
    try:return json.load(gzip.open(path))
    except EOFError:return None
def record(i,app,native,continued):
    c=cases[i];unit=(assets/c['file']).read_bytes()
    words=next(r.split()for r in unit.decode('utf16' if unit[:2]==b'\xff\xfe' else 'utf8').splitlines()if r.startswith('UNIT'))
    lumens=words[3]=='L'
    states=['original','repeat','edited','reopened']
    expected=sum(int(o['par'][2])for o in c['objects']if o['type']in c['sourceTypes'])
    assert app['sha']==c['sha']==native['sha'].upper()==native['sampleSha'].upper()
    assert native['target']==editobject(i)
    assert all(not native[k]['ignoreErrors']for k in states)
    assert app['undoRedo']and app['traceEqual']and app['layoutEqual']
    assert app['layout']['geometry']!=app['editedLayout']['geometry']
    missing=[]
    hidden=[j for j,o in enumerate(c['objects'],1)if any(p[0]=='4' and p[5]=='1' for p in o['props'])]
    for k in ['layout','editedLayout','reopenedLayout']:
        objects={f['SurfaceNumber'] for f in app[k]['surfaces']if f['faces']>0}
        missing.extend((k,j)for j,o in enumerate(c['objects'],1)if o['type']!='NULL' and j not in objects and j not in hidden)
    if continued:
        assert continued['sha']==native['sha']
        assert all(continued[k]['ignoreErrors']for k in states)
    result=dict(id=i,file=c['file'],sha=app['sha'],unit='lm'if lumens else 'W',editObjective=editobject(i),
        x=c['afterX'],nominal=expected,localEditAndReopenEqual=True,hidden=hidden,missingVisibleNonNullMeshes=missing,strict={},diagnostic={})
    for group,run in [('strict',native),('diagnostic',continued)]:
        if not run:continue
        for phase in states:
            a=app[phase if phase!='repeat'else 'original']
            r=run[phase]
            assert a['x']==r['x']==(c['beforeX']if phase in states[:2]else c['afterX'])
            assert a['rays']==r['analysis']==expected
            assert [r['split'],r['scatter'],r['polarization']]==[v=='1'for v in c['settings'][7:10]]
            nativeComplete=bool(r['success']and r['progress']==100 and not r['dead'])
            if not nativeComplete and group=='strict':assert continued
            stage=dict(native=summary(r),local=summary(a),strictComplete=group=='strict'and nativeComplete,detectors={})
            assert set(r['detectors'])==set(a['detectors']) and r['detectors']
            for j,ref in r['detectors'].items():
                local=a['detectors'][j]; x=np.asarray(local['lumens'if lumens else 'pixels']); y=np.asarray(ref['pixels'])
                assert x.size==y.size==local['rows']*local['cols']==ref['rows']*ref['cols']
                assert local['rows']==ref['rows'] and local['cols']==ref['cols']
                assert np.isfinite(x).all()and np.isfinite(y).all()
                delta=abs(x-y)
                power=float(x.sum()) if lumens else local['power']
                stats=dict(hitsLocal=local['hits'],local=power,zos=ref['power'],difference=power-ref['power'],
                     pixels=x.size,peak=float(delta.max()),mae=float(delta.mean()),peakCol=int(delta.argmax()%local['cols']),
                     peakRow=int(delta.argmax()//local['cols']),above1e12W=None if lumens else int((delta>1e-12).sum()))
                stage['detectors'][j]=stats
                exported.append([i,c['file'],group,phase,j,result['unit'],expected,a['branches'],a['segments'],stats['hitsLocal'],
                    r['success'],r['progress'],r['dead'],r['threshold'],stage['strictComplete'],*list(stats.values())[1:]])
            result[group][phase]=stage
    return result

if __name__=='__main__':
    records={};exported=[]
    for i in extra:
        app,native,continued=[read(k,i)for k in ('app','native','continued')]
        if not app or not native:continue
        if not continued and any(native[k]['dead']or not native[k]['success']for k in ('original','repeat','edited','reopened')):continue
        entry=record(i,app,native,continued)
        records[i]=entry
        a=entry['strict']['original']
        review=entry['diagnostic'].get('original',a)
        print(i,entry['unit'],a['local']['rays'],'strict dead',a['native']['dead'],'extra'if review is not a else 'strict',
              'delta/mae/peak',[(round(d['difference'],12),round(d['mae'],13),round(d['peak'],13)) for d in review['detectors'].values()],
              entry['missingVisibleNonNullMeshes'])
    (base/'grid-analysis.json').write_text(json.dumps(records,indent=2,ensure_ascii=False),encoding='utf8')
    with (base/'grid-detectors.csv').open('w',encoding='utf-8-sig',newline='')as f:
        out=csv.writer(f)
        out.writerow(['id','file','group','phase','detector','unit','nominal','localBranches','localSegments','localHits',
                      'apiSuccess','progress','deadError','threshold','strictComplete','app','zos','delta','pixels','peak','mae','col','row','over_1e-12_W'])
        out.writerows(exported)
    print('Count',len(records),'source rays per stage',sum(q['nominal']for q in records.values()),'strict all 4',
          sum(all(s['strictComplete']for s in r['strict'].values())for r in records.values()))
    print('Outstanding',sorted(set(extra)-set(records)))

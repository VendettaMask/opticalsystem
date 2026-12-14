"""Join current catalog and UI replay; links indicate available evidence, never a pass by themselves."""
from inventory import *
from collections import Counter
import argparse
import gzip
import os
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('--output',type=Path,default=base)
output=parser.parse_args().output
def link(path):return Path(os.path.relpath(path,output)).as_posix()
archive=base.parent
past=json.loads((archive/'edit/results.json').read_text(encoding='utf-8-sig'))
layouts={q['file']:q for q in past}
assert len(cases)==64 and len(layouts)==64
evidence={
 'crystal/README.md':[1,2,3,4,5,7,14,17,61,84,85,101,102,104],
 'boolean-scatter/SOBOL.md':[1,8,11,25,37,84,85],
 'verification/blocked.md':[12,45,56,67,68,69],
 'fiber/README.md':[23],
 'nsc-grin/README.md':[33],
 'boolean-scatter/README.md':[37],
 'gradium/README.md':[44],
 'lightning/RESULTS.md':[47,48],
 'scatter/README.md':[93],
 'importance/NATIVE.md':[96],
 'bsdf/README.md':[98,99],
 'led-input/paired/README.md':[102]
}
analysis=json.loads((base/'analysis.json').read_text(encoding='utf-8'))
grids=json.loads((output/'grid-analysis.json').read_text(encoding='utf-8'))
history={path:path.read_text(encoding='utf-8').casefold()for path in archive.parent.glob('2026-1[12]-*/nsc-*/README.md')
         if '2026-11-29'<=path.parent.parent.name<'2026-12-13' and path.parent.name!='nsc-edit-trace'}
summary=Counter()
with (output/'coverage.csv').open('w',encoding='utf-8-sig',newline='')as f:
    writer=csv.writer(f)
    writer.writerow(['id','file','sha256','sourceTypes','layout','sourcePar2BeforeArrays','declaredAfterArrays','editAndLayoutRestored','thisBatch','otherEvidenceDec13','historicalFilenameMentions'])
    for i,c in cases.items():
        r=layouts[c['file']]
        assert r['SourceSha256']==c['sha']and r['ok']and r['originalGeometry']!=r['editedGeometry']==r['restoredGeometry']
        types=c['sourceTypes']
        sources=[o for o in c['objects'] if o['type'] in types]
        assert bool(types)==bool(c['layout'])
        nominal=sum(int(o['par'][2])for o in sources)
        if sum(o['par'][1] for o in sources)!=c['layout']:
            assert i in (12,69) and len(sources)==1
            # Independently documented in the Wineglass and White LED experiment reports.
            nominal*={12:271,69:25}[i]
        paths=[archive/k for k,ids in evidence.items()if i in ids]
        assert all(path.is_file()for path in paths)
        refs=[link(path)for path in paths]
        if i in selected:
            assert analysis[str(i)]['stages']['original']['rays']==nominal
            status='tracked-all-three-states'
        elif str(i) in grids:
            item=grids[str(i)]
            assert item['nominal']==nominal and item['sha']==c['sha'] and item['localEditAndReopenEqual']
            status='detector-grids-three-states'if all(r['strictComplete']for r in item['strict'].values())else'detector-grids-strict-interrupted'
        elif not sources:status='no-source'
        elif refs:status='prior-scope-see-link'
        else:status='current-full-chain-not-indexed'
        summary[status]+=1
        writer.writerow([i,c['file'],c['sha'],' '.join(types),c['layout'],'+'.join(str(int(o['par'][2]))for o in sources),nominal,
                         'yes',status,' | '.join(refs),' | '.join(link(path)
                         for path,text in history.items()if Path(c['file']).stem.casefold()in text)])
print(summary)
detector=[]
with (output/'detectors.csv').open('w',encoding='utf-8-sig',newline='')as f:
    writer=csv.writer(f)
    writer.writerow(['id','file','stage','detector','shots','hits','local_W','zos_W','diff_W','full_pixels','MAE_W','peak_W','zos_repeat_peak_W',
                     'pixels_gt_1e-12_W','max_launch_mm','max_detector_xyz_mm','max_detector_lmn','max_ray_power_W'])
    for i,c in analysis.items():
        app,native=[json.load(gzip.open(base/f'{which}-{i}.json.gz'))for which in ['app','native']]
        for state,s in c['stages'].items():
            for det,d in s['detectors'].items():
                if state=='original':detector.append(d)
                a,b=[p[state]['detectors'][det]['pixels']for p in (app,native)]
                def high(key):return max((g[key]for g in d['pairs']),default='')
                writer.writerow([i,c['file'],state,det,s['rays'],d['hits'],d['watts'],d['nativeWatts'],d['deltaWatts'],len(a),d['pixels']['mean'],
                                 d['pixels']['peak'],d['nativeRepeatPixels']['peak'],sum(abs(x-y)>1e-12 for x,y in zip(a,b,strict=True)),
                                 high('launchMm'),high('positionMm'),high('direction'),high('power')])
print(len(detector),sum(q['size'][0]*q['size'][1]for q in detector),sum(q['hits']for q in detector))
for state in ('original','edited','reopened'):
    print(state,sum(g['stages'][state]['rays']for g in analysis.values()),sum(d['hits']for g in analysis.values()for d in g['stages'][state]['detectors'].values()))


"""ZRD reports incoming directions. A segment's outgoing direction is the next native incoming direction."""
from pathlib import Path
from math import dist
import json
root=Path(__file__).resolve().parent
def data(file):return json.loads((root/(file+'.json')).read_text(encoding='utf8'))
native=data('native')
local=data('core')
assert set(native)==set(local)
def assess(a,b):
    assert b['success'] and b['dead']==0 and len(b['segments'])==len(a['segments'])+1
    assert b['scale']==a['Scale'] and b['faces']==a['Surfaces']
    row=dict(segments=len(a['segments']),positionMm=0,direction=0,normal=0,
             geometricPathMm=0,opticalPathMm=0,powerW=0,detectorW=max(abs(i-j) for i,j in zip(a['detectors'],b['detectors'],strict=True)))
    length=optical=0.
    for k,(s,n) in enumerate(zip(a['segments'],b['segments'][1:])):
        assert [s['hitObj'],s['hitFace']]==[n['hitObj'],n['hitFace']],(k,s,n)
        row['positionMm']=max(row['positionMm'],dist(s['end'],[n[j] for j in 'xyz']))
        if k+2<len(b['segments']):
            row['direction']=max(row['direction'],dist(s['direction'],[b['segments'][k+2][j] for j in 'lmn']))
        row['normal']=max(row['normal'],dist(s['normal'],[n[j+'Norm'] for j in 'xyz']))
        length+=n['pathLength']
        optical+=n['pathLength']*n['index']
        row['geometricPathMm']=max(row['geometricPathMm'],abs(s['CumulativePathLength']-length))
        row['opticalPathMm']=max(row['opticalPathMm'],abs(s['CumulativeOpticalPathLength']-optical))
        row['powerW']=max(row['powerW'],abs(s['Intensity']-n['intensity']))
    return row
score={}
for name,a in local.items():
    b=native[name]
    assert a['Sha256'].lower()==b['sha'].lower()
    score[name]=assess(a,b['result'])
for name,b in data('native-edit').items():
    score[name]=assess(local['rescale'],b)
print('Count',len(score),'segments',sum(s['segments'] for s in score.values()))
print('Maximum',{key:max(v[key] for v in score.values()) for key in score['forward'] if key!='segments'})
(root/'score.json').write_text(json.dumps(score,indent=2),encoding='utf8')
assert all(v<1e-12 for row in score.values() for k,v in row.items() if k!='segments')


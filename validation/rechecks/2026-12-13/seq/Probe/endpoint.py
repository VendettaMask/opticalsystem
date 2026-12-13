"""Independent output-address diagnostic. Never passed to the simulator or validation gates."""
import csv
import json
from pathlib import Path
import numpy as np
from PIL import Image

here = Path(__file__).resolve().parent
session = here.parents[1]
archive = here.parents[2]/'2026-11-29/full-resolution-image/native'
h, w = 480, 640
n = w*h


def rgb(path):
    with Image.open(path) as im:
        assert im.size == (w,h)
        return np.array(im.convert('RGB'), dtype=np.int16)


def plane(name, c):
    data = np.fromfile(here/'bin/latest'/f'{name}-{c}.bin', '<f8')
    return data[:2*n].reshape(h,w,2), data[2*n:-n-9].reshape(h+2,w+2), data[-n:].max()


def audit(trial, rows):
    name = trial['Name']
    planes = [plane(name,c) for c in range(3)]
    exposure = max(t[2] for t in planes)
    source = rgb(trial['settings']['SourceFile'])
    xcode, ycode, none, native = [rgb(archive/name/(key+'.png'))
                                  for key in ('code-x-code','code-y-code','photo-none','photo-on')]
    app = rgb(session/'verification'/(name+'.png'))
    metrics = []
    for c,(mapping, blurred, _) in enumerate(planes):
        # A one-based flattened address at the right endpoint resolves to
        # column -1 of the preceding displayed row. Extrapolate the inverse
        # field from its first two samples. Never index into adjacent memory.
        xy = np.zeros((h,2))
        xy[1:] = 2*mapping[:-1,0] - mapping[:-1,1]
        ix, iy = np.rint(xy).astype(int).T
        valid = (np.arange(h)>0)&(ix>=0)&(ix<w)&(iy>=0)&(iy<h)
        live = (xcode[:,-1,c]!=0)&(ycode[:,-1,c]!=0)
        assert np.array_equal(live, valid)
        for idx, encoded in [(ix,xcode),(iy,ycode)]:
            assert np.array_equal((encoded[live,-1,c]-1)//4, idx[live]%64)
        # Period-64 codes alone do not distinguish the ten candidate columns.
        # Check all alternatives with the native lens-free photograph.
        candidates = []
        if live.any():
            for offset in range(0,w,64):
                d = abs(source[iy[live],ix[live]%64+offset,c]-none[live,-1,c])
                candidates.append(dict(offset=offset,max=int(d.max()),withinOne=int((d<=1).sum())))
        test = np.zeros(h,dtype=int)
        test[valid] = np.rint(255*blurred[iy[valid]+1,ix[valid]+1]/exposure)
        delta = abs(test-native[:,-1,c])
        metrics.append(dict(system=name, channel='RGB'[c],live=int(live.sum()),matches=int((valid==live).sum()),
                            sourcePeriodCheck=candidates, signalMAE=float(delta[live].mean()) if live.any() else None,
                            max=int(delta.max()), releaseMax=int(abs(app[:,-1,c]-native[:,-1,c]).max())))
        for j in range(h):
            rows.append([name,'RGB'[c],w-1,j,ix[j] if valid[j] else '',iy[j] if valid[j] else '',
                         native[j,-1,c],app[j,-1,c],test[j],delta[j]])
    return metrics


details, summary = [], []
for trial in json.loads((session/'verification/image-comparison.json').read_bytes()):
    summary.extend(audit(trial,details))
assert len(details)==2*3*h
with (here/'endpoint.csv').open('w', newline='',encoding='utf8') as f:
    writer=csv.writer(f)
    writer.writerow(['system','channel','output_x','output_y','probe_x','probe_y','native','release','probe','probe_abs'])
    writer.writerows(details)
(here/'endpoint.json').write_text(json.dumps(summary,indent=2)+'\n',encoding='utf8')
print([(r['channel'],r['live'],r['max'],r['releaseMax']) for r in summary])

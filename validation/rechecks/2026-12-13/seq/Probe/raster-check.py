"""Independent coordinate codes are read here for diagnosis, never by the simulator."""
import json
from pathlib import Path
import numpy as np
from PIL import Image

here = Path(__file__).resolve().parent
archive = here.parents[2] / '2026-11-29/full-resolution-image/native'
h, w = 480, 640
yy, xx = np.indices((h,w))
inside = (xx>=16)&(xx<w-16)&(yy>=16)&(yy<h-16)


def code(name, axis, channel, index):
    with Image.open(archive / name / f'code-{axis}-code.png') as image:
        encoded = np.asarray(image.convert('RGB'),dtype=int)[:,:,channel]
    return index + (((encoded-1)//4 - index + 32)%64) - 32, encoded != 0


def ranges(mask):
    edges = np.flatnonzero(np.diff(np.r_[False,mask,False].astype(int)))
    return [[int(a),int(b-1)] for a,b in edges.reshape(-1,2)]


records = []
for name in ('Binocular_System','Beam Expander'):
    for c in range(3):
        raw = np.fromfile(here/'bin/latest'/f'{name}-{c}.bin', '<f8')
        grid = raw[:2*h*w].reshape(h,w,2)
        gx,gy = grid[:,:,0],grid[:,:,1]
        sx,valid_x = code(name,'x',c,xx)
        sy,valid_y = code(name,'y',c,yy)
        valid = valid_x & valid_y & (sx>=0)&(sx<w)&(sy>=0)&(sy<h)
        mirror = (np.max(np.abs(gx-gx[::-1])) <= np.finfo(float).eps*64*(w-1)
                  and np.max(np.abs(gy+gy[::-1]-h+1)) <= np.finfo(float).eps*64*(h-1))
        spans = gx.min()<0 or gx.max()>w-1 or gy.min()<0 or gy.max()>h-1
        dx = (xx+1)/(2*w-1) if spans else 0
        dy = np.where(mirror & (yy<h/2),yy+1,yy-h)/(2*h-1) if spans else 0
        def shifted(grid):
            v,u = np.gradient(grid)
            return grid + dx*u + dy*v
        rx,ry = shifted(gx),shifted(gy)
        record = dict(name=name,channel='RGB'[c],unavailable=int(np.sum(~valid)),
                      rightmostNoSignalRanges=ranges(~(valid_x & valid_y)[:,-1]),
                      secondFromRightNoSignalRanges=ranges(~(valid_x & valid_y)[:,-2]))
        for key,mask in [('full',valid), ('interior',inside&valid)]:
            original = mask & ((np.rint(gx)!=sx)|(np.rint(gy)!=sy))
            corrected = mask & ((np.rint(rx)!=sx)|(np.rint(ry)!=sy))
            record[key] = dict(decoded=int(np.sum(mask)), rawAddressDifferences=int(np.sum(original)),
                               registeredAddressDifferences=int(np.sum(corrected)))
        records.append(record)
(here/'raster-check.json').write_text(json.dumps(records,indent=2)+'\n', encoding='utf8')

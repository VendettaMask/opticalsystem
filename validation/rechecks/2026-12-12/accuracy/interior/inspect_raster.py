"""Read-only comparison of the archived full frames and the stage before raster warping.
Run Capture.csproj against the d74d076c7 product with arguments . <this-dir>/bin/data.
The independent coordinate controls are diagnostic only and never feed the product.
"""
import hashlib
import json
from pathlib import Path
import numpy as np
from PIL import Image

folder = Path(__file__).resolve().parent
rechecks = folder.parents[2]
frames = rechecks/'2026-11-29/full-resolution-image'
baseline = rechecks/'2026-12-08/remaining-24/final-images'
yy, xx = np.indices((480, 640))
def read(path):
    with Image.open(path) as image:
        values = np.asarray(image.convert('RGB'), dtype=np.int16)
    assert values.shape == (480, 640, 3)
    return values
def report(name):
    native = frames / 'native' / name
    values = read(baseline / (name + '.png'))
    reference = read(native / 'photo-on.png')
    diff = np.abs(values - reference)
    no_core = read(frames/'corrected'/name/'photo-none.png')
    no_native = read(native/'photo-none.png')
    no_diff = np.abs(no_core - no_native)
    outer = (xx < 2) | (xx >= 638) | (yy < 2) | (yy >= 478)
    def peak(mask):
        y, x, c = np.unravel_index(np.argmax(np.where(mask[:, :, None], diff, -1)), diff.shape)
        return dict(x=int(x), y=int(y), channel='RGB'[c], delta=int(diff[y,x,c]),
                    current=values[y,x].tolist(), reference=reference[y,x].tolist(),
                    withoutAberrations=no_core[y,x].tolist(), referenceWithoutAberrations=no_native[y,x].tolist())
    inner = peak(~outer)
    result = {'fullMaximum': peak(np.ones_like(outer)), 'fullMAE': float(diff.mean()),
              'interiorMaximum':inner, 'outerTwoPixelMaximum':peak(outer),
              'fullChannelCount':diff.size,
              'interiorChannelsAtLeast64':int(((diff>=64) & (~outer)[:,:,None]).sum()),
              'ofTheseStillOver32WithoutAberrations':int(((diff>=64) & (~outer)[:,:,None] & (no_diff>32)).sum()),
              'diagnosticOnly': []}
    for c in range(3):
        raw = np.fromfile(folder/'bin/data'/(name+'-'+str(c)+'.bin'))
        n = xx.size
        grid = raw[:2*n].reshape(480,640,2)
        prewarp = raw[2*n:3*n].reshape(480,640)
        xc = read(native/'code-x-code.png')[:,:,c]
        yc = read(native/'code-y-code.png')[:,:,c]
        # Decode mod 64 and select the representative nearest the output pixel.
        src_x = xx + ((xc-1)//4-xx+32)%64 - 32
        src_y = yy + ((yc-1)//4-yy+32)%64 - 32
        valid = (xc>0)&(yc>0)&(src_x>=0)&(src_x<640)&(src_y>=0)&(src_y<480)
        predicted = prewarp[src_y[valid],src_x[valid]]*255
        delta = np.abs(predicted-reference[:,:,c][valid])
        y, x = inner['y'], inner['x']
        result['diagnosticOnly'].append(dict(
            channel='RGB'[c], validCodeCount=int(valid.sum()), unavailableCodeCount=int((~valid).sum()),
            gridAtInteriorPeak=grid[y,x].tolist(), decodedAtInteriorPeak=[int(src_x[y,x]),int(src_y[y,x])],
            maxUnnormalizedDifferenceWithDecodedCoordinates=float(delta.max()),
            meanUnnormalizedDifferenceWithDecodedCoordinates=float(delta.mean()),
            dumpSha256=hashlib.sha256(raw.tobytes()).hexdigest()))
    return result

details = {name:report(name) for name in ('Binocular_System','Beam Expander')}
(folder/'interior-baseline.json').write_text(json.dumps(details,indent=2)+'\n',encoding='utf8')

"""Check the full CPU images, including the independent pre-integration probe."""
import argparse
import hashlib
import json
import sys
from pathlib import Path

import numpy as np
from PIL import Image

folder = Path(__file__).resolve().parent
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--capture', type=Path, help='Current probe directory, including the application PNGs.')
parser.add_argument('--historical-capture', type=Path, help='Pre-edge probe input for the frozen convolution comparison.')
parser.add_argument('--output', type=Path)
args = parser.parse_args()
latest = args.capture or folder/'bin/latest'
release_dir = args.capture or folder.parents[1]/'verification'
historical = args.historical_capture
output = args.output or ((args.capture or folder)/'results.json')
sys.path.insert(0,str(folder.parent/'registration'))
from projection import sim
from reconstruct import current
rechecks = folder.parents[2]
previous = rechecks / '2026-12-12/followup'
h, w = 480, 640
yy, xx = np.indices((h, w))
inner = (xx >= 16) & (xx < w-16) & (yy >= 16) & (yy < h-16)
regions = dict(full=xx >= 0, right16=xx >= w-16, interior=inner, border=~inner)


def pixels(path):
    with Image.open(path) as image:
        assert image.size == (w, h)
        return np.asarray(image.convert('RGB'), dtype='int16')


def plane(name, channel, capture):
    data = np.fromfile(capture / f'{name}-{channel}.bin', '<f8')
    n = w*h
    coords = data[:2*n].reshape(h, w, 2)
    blurred = data[2*n:-n-9].reshape(h+2, w+2)
    return coords[:, :, 0], coords[:, :, 1], blurred, data[-n-9:-n].reshape(3, 3), data[-n:].reshape(h, w)


def sample(z, x, y):
    x = np.clip(x, 0, z.shape[1]-1)
    y = np.clip(y, 0, z.shape[0]-1)
    a, b = x.astype(int), y.astype(int)
    ax, by = np.minimum(a+1, z.shape[1]-1), np.minimum(b+1, z.shape[0]-1)
    u, v = x-a, y-b
    return ((1-u)*z[b,a]+u*z[b,ax])*(1-v) + ((1-u)*z[by,a]+u*z[by,ax])*v


def predict(x, y, blurred, concentration, old):
    ux, uy = np.gradient(x)[::-1]
    vx, vy = np.gradient(y)[::-1]
    spans = x.min()<0 or x.max()>w-1 or y.min()<0 or y.max()>h-1
    eps = np.finfo(float).eps * 128
    mirror = (np.max(np.abs(x-x[::-1])) <= eps*(w-1)/2
              and np.max(np.abs(y+y[::-1]-h+1)) <= eps*(h-1)/2)
    du = (xx+1)/(2*w-1) if spans else 0
    dv = np.where(mirror & (yy<h/2), yy+1, yy-h)/(2*h-1) if spans else 0
    px, py = x + du*ux + dv*uy, y + du*vx + dv*vy
    dx, dy = np.minimum(x, w-1-x), np.minimum(y, h-1-y)
    probability = sample(concentration, 2*(x+.5)/w, 2*(y+.5)/h)
    count = 1 / probability
    multiple = np.minimum(1, count-1)
    radius = np.minimum(16, .5*count)
    gap_x = dx - np.minimum(radius, 16*(np.abs(ux) + np.abs(uy)))
    gap_y = dy - np.minimum(radius, 16*(np.abs(vy) + np.abs(vx)))
    fraction = np.sqrt(multiple) * np.clip(np.minimum(gap_x, gap_y), 0, 1)
    projected_y = py
    if mirror:
        projected_y = y + (py-y)*np.minimum(1, np.abs(2*y-h+1)/32)
    width_x, width_y = np.abs(ux-1)+np.abs(uy), np.abs(vy-1)+np.abs(vx)
    assert width_x.max() < 1 and width_y.max() < 1

    def cell(t, width):
        base = np.floor(t)
        return base + np.clip(.5+(t-base-.5)/np.maximum(width, np.finfo(float).tiny), 0, 1)

    def footprint(t, a, b):
        base = np.floor(t)
        maximum = np.maximum(abs(a),abs(b))
        minimum = np.minimum(abs(a),abs(b))
        distance = abs(t-base-.5)
        support = (maximum+minimum)/2
        area = np.where(distance>=support,0,
                        np.where(distance<=(maximum-minimum)/2,.5-distance/np.maximum(maximum,1e-40),
                                 .5*(support-distance)**2/np.maximum(maximum*minimum,1e-40)))
        return base+np.where(t-base>.5,1-area,area)

    if spans:
        integrated = sample(blurred, 1 + footprint(px, ux-1, uy), 1 + footprint(projected_y, vy-1, vx))
    else:
        integrated = sample(blurred, 1 + cell(px, width_x), 1 + cell(py, width_y))
    correction = np.ones_like(old)
    if spans:
        for coord, size, terminal, edge in (
                (px,w,xx==w-1,dx), (py,h,(yy==0) | (mirror & (yy==h-1)),dy)):
            coverage = np.clip(np.minimum(coord+1, size-coord), 0, 1)
            integrated *= np.where(terminal, coverage, 1)
            crossing = np.maximum(0,1-2*np.abs(edge))
            correction *= 1-np.where(terminal,0,1-coverage)*crossing*probability*multiple
    return correction * (old + fraction * (integrated-old))


def display(v):
    return np.rint(255 * v / v.max()).astype('int16')


def summary(product, native):
    diff = np.abs(product-native)
    result = {}
    for name, mask in regions.items():
        values = diff[mask].astype(float)
        y,x,c = np.unravel_index(np.argmax(np.where(mask[:,:,None],diff,-1)),diff.shape)
        result[name] = dict(channels=values.size, mae=float(values.mean()), rms=float(np.sqrt(np.mean(values**2))),
            maximum=int(values.max()), at=[int(x),int(y),'RGB'[c]], native=int(native[y,x,c]), product=int(product[y,x,c]))
    return result


report = dict(core=(latest/'core.sha256').read_text().strip(), samples=[])
for trial in json.loads((previous/'delivery/image-comparison.json').read_bytes()):
    name = trial['Name']
    baseline = pixels(previous/'delivery'/(name+'.png'))
    native = pixels(previous/'native'/name/'source-x1.png')
    assert np.array_equal(native,pixels(rechecks/'2026-11-29/full-resolution-image/native'/name/'photo-on.png'))
    post = [plane(name,c,latest) for c in range(3)]
    product = np.stack([p[-1] for p in post],axis=2)
    release = pixels(release_dir/(name+'.png'))
    assert np.array_equal(display(product),release)
    record = dict(name=name, referenceSha256=hashlib.sha256((previous/'native'/name/'source-x1.png').read_bytes()).hexdigest(),
                  unequalChannelsVsApp=int(np.count_nonzero(display(product) != release)),
                  before=summary(baseline,native), after=summary(display(product),native))
    for key,image in [('before',baseline), ('after',release)]:
        errors = np.abs(image-native)
        record[key]['channelMAE'] = np.mean(errors,axis=(0,1)).tolist()
        record[key]['pixelsAtLeast64'] = int(np.count_nonzero(np.max(errors,axis=2)>=64))
    assert all(a <= b for a,b in zip(record['after']['channelMAE'],record['before']['channelMAE']))
    if args.capture is None and (folder/'bin/data').exists():
        pre = [plane(name,c,folder/'bin/data') for c in range(3)]
        before = [plane(name,c,folder/'bin/before-spectrum') for c in range(3)]
        spectral = [plane(name,c,folder/'bin/spectral') for c in range(3)]
        assert all(np.array_equal(a,b) for p,q in zip(pre,before) for a,b in zip(p[:-1],q[:-1]))
        assert all(np.array_equal(a,b) for p,q in zip(before[:2],post[:2]) for a,b in zip(p[:-1],q[:-1]))
        assert all(np.array_equal(a,b) for p,q in zip(spectral,post) for a,b in zip(p[:-1],q[:-1]))
        assert not np.array_equal(before[2][0],post[2][0])
        assert np.array_equal(display(np.stack([p[-1] for p in pre],axis=2)),baseline)
        predicted = np.stack([sim(*p[:-1],predict(*p)) for p in pre],axis=2)
        first = np.stack([p[-1] for p in before],axis=2)
        assert np.array_equal(display(first),pixels(folder.parent/'registration/pre-spectrum'/(name+'.png')))
        assert np.array_equal(display(predicted),display(first))
        record['historicalProjectionUnequalBytes'] = int(np.count_nonzero(display(predicted)!=display(first)))
        record['redGreenUpstreamIdentical'] = True
        record['correctedBlueUpstreamMatchesSpectralControl'] = True
        record['spectralControlOnly'] = summary(display(np.stack([p[-1] for p in spectral],axis=2)),native)
    # The prior edge mapping must use the frozen inputs from before the
    # change to PSF angles. Current convolutions have different PSF samples.
    if historical is not None:
        edge_previous = pixels(folder.parents[1]/'edge-next/previous'/(name+'.png'))
        prior_inputs = [plane(name,c,historical) for c in range(3)]
        predicted_prior = np.stack([current(*p[:-1],prior_edge=True) for p in prior_inputs],axis=2)
        record['priorEdgeUnequalBytes'] = int(np.count_nonzero(display(predicted_prior)!=edge_previous))
        assert not record['priorEdgeUnequalBytes']
    predicted = np.stack([current(*p[:-1]) for p in post],axis=2)
    record['independentProbeMaxFloatDifference'] = float(np.max(np.abs(predicted-product)))
    record['independentProbeUnequalBytes'] = int(np.count_nonzero(display(predicted)!=display(product)))
    assert not record['independentProbeUnequalBytes']
    for region in regions:
        for key in ('mae','maximum'):
            assert record['after'][region][key] <= record['before'][region][key], (name,region,key)
    report['samples'].append(record)
assert len(report['samples']) == 2
output.write_text(json.dumps(report,indent=2)+'\n', encoding='utf8')

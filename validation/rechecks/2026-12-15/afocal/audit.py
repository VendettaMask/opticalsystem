"""Compare all native RGB bytes and optionally verify the two complete CPU captures."""
from pathlib import Path
import hashlib
import json
import sys
from PIL import Image
import numpy as np

here = Path(__file__).resolve().parent
archive = here.parents[1]
previous = archive/'2026-12-13/image-refine/final'
native = archive/'2026-11-29/full-resolution-image/native'
h, w = 480, 640
row, col = np.indices((h, w))
inside = (row >= 16) & (row < h-16) & (col >= 16) & (col < w-16)
regions = {'full': col >= 0, 'inside': inside, 'border': ~inside,
           'right16': col >= w-16, 'top': row == 0, 'lastColumn': col == w-1}


def rgb(path):
    with Image.open(path) as image:
        assert image.size == (w, h)
        return np.asarray(image.convert('RGB'), dtype=np.int16)


def digest(image):
    return hashlib.sha256(image.astype('uint8').tobytes()).hexdigest()


def audit(image, reference):
    delta = np.abs(image-reference)
    result = {}
    for name, mask in regions.items():
        area = delta[mask]
        y, x, c = np.argwhere(mask[:, :, None] & (delta == area.max()))[0]
        result[name] = dict(count=area.size, mae=area.mean(), peak=int(area.max()),
            peakRGB=area.max(axis=0).tolist(), sumRGB=area.sum(axis=0).tolist(),
            where=[int(x), int(y), 'RGB'[c]], observed=int(image[y, x, c]), native=int(reference[y, x, c]))
    return dict(rgbSha256=digest(image), regions=result)


def compare_cpu(name, image):
    before, after = (here/'bin'/stage for stage in ['prior', 'revised'])
    fields = {}
    planes = []
    for channel in range(3):
        data = np.fromfile(after/f'{name}-{channel}.bin', '<f8')
        assert np.all(np.isfinite(data)) and data.size == 3*h*w + (h+2)*(w+2) + 9
        planes.append(data[-h*w:].reshape(h, w))
    array = np.stack(planes, axis=-1)
    assert np.array_equal(np.rint(array*255/array.max()), image)
    for suffix in ('.grid', '.png', *(f'-{ch}.{ext}' for ch in range(3) for ext in ('bin', 'psf'))):
        filename = name + suffix
        raw = (after/filename).read_bytes()
        assert raw == (before/filename).read_bytes(), filename
        fields[filename] = hashlib.sha256(raw).hexdigest()
    return fields


summary, hashes = {}, {}
for lens in ('Binocular_System', 'Beam Expander'):
    ref = rgb(native/lens/'photo-on.png')
    old = rgb(previous/(lens+'.png'))
    new = rgb(here/'final'/(lens+'.png'))
    a, b = np.abs(old-ref), np.abs(new-ref)
    item = dict(nativeRgbSha256=digest(ref), previous=audit(old, ref), current=audit(new, ref),
                improved=int(np.sum(b < a)), worse=int(np.sum(b > a)), unchanged=int(np.sum(a == b)))
    assert item['worse'] == 0 and item['improved'] > 0
    assert np.array_equal(old[inside], new[inside])
    for key in regions:
        prior, after = (item[stage]['regions'][key] for stage in ['previous', 'current'])
        assert after['peak'] <= prior['peak'] and after['mae'] <= prior['mae']
        assert np.all(np.asarray(after['sumRGB']) <= prior['sumRGB'])
        print(lens, key, f"{prior['mae']:.8f} → {after['mae']:.8f}", prior['peakRGB'], after['peakRGB'])
    if '--cpu' in sys.argv:
        hashes.update(compare_cpu(lens, new))
    summary[lens] = item


def record(filename, new):
    path = here/filename
    if path.exists():
        assert json.loads(path.read_text(encoding='utf8')) == new, f'Unexpected change in {filename}'
    else:
        path.write_text(json.dumps(new, indent=2)+'\n', encoding='utf8')


record('audit.json', summary)
if hashes:
    core = {stage: (here/'bin'/stage/'core.sha256').read_text() for stage in ['prior', 'revised']}
    record('cpu.json', dict(coreSha256=core, identicalFilesSha256=hashes))

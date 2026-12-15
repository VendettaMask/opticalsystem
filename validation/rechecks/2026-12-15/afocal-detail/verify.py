"""Run measure.ps1 for each build, then python -B verify.py. Add --full for both raw RGB captures."""
import hashlib
import json
from pathlib import Path
import sys
import numpy as np
from PIL import Image

here = Path(__file__).resolve().parent
before, after = [json.loads((here/(label+'.json')).read_text(encoding='utf8')) for label in ['before', 'current']]
report = {}
for label, results in [('before', before), ('after', after)]:
    errors = []
    for entry in results['pitch']:
        vectors = np.array([[p['x'], p['y']] for p in entry['corners']]).reshape(2, 2, 2)
        # Recover each central derivative separately from the means on opposite edges.
        x = np.diff(vectors.mean(axis=1), axis=0).ravel()
        y = np.diff(vectors.mean(axis=0), axis=0).ravel()
        expected = np.sqrt((np.dot(x, x) + np.dot(y, y))/2)
        errors.append(float(abs(expected-entry['actual'])))
    report[label] = dict(pitchDifferenceBetweenReflections=abs(results['pitch'][0]['actual']-results['pitch'][1]['actual']),
                         pitchErrors=errors, missingPointKernels=sum(not control['cells'] for control in results['pointControls']))
assert min(report['before']['pitchErrors']) > 1e-6
assert max(report['after']['pitchErrors']) < 1e-14
assert report['after']['pitchDifferenceBetweenReflections'] < 1e-11
assert after['gridDetectorPitch']['different'] == 0 and before['gridDetectorPitch']['different'] > 0
for basis in after['basis']:
    assert basis['mean']['different'] == basis['coefficients']['different'] == 0
for control in after['pointControls']:
    w, h, out_w, out_h = control['dimensions']
    # One central source cell, integrated directly on the output pixel boundaries.
    def share(count, target):
        edges = np.linspace(0, count, target+1)
        return np.maximum(0., np.minimum(edges[1:], count//2+1) - np.maximum(edges[:-1], count//2))
    ideal = np.outer(share(h, out_h), share(w, out_w))
    observed = np.zeros((out_h, out_w))
    for p in control['cells']:
        observed[p['y'], p['x']] = p['value']
    assert np.allclose(ideal/ideal.max(), observed, rtol=0, atol=1e-12)

if '--full' in sys.argv:
    # The earlier App and the current App include other concurrent edits.
    # Keep that comparison, and additionally isolate just the source-lattice
    # changes by rebuilding with the prior pitch, basis and PSF-grid functions.
    earlier = here/'bin/prior'
    baseline = here/'bin/control'
    result = here/'bin/revised'
    control = json.loads((here/'control.json').read_text(encoding='utf8'))
    assert (earlier/'core.sha256').read_text().strip() == before['coreSha256']
    assert (baseline/'core.sha256').read_text().strip() == control['coreSha256']
    assert (result/'core.sha256').read_text().strip() == after['coreSha256']
    h, w = 480, 640
    n = h*w
    report['capturedImages'] = {}
    for name in ('Binocular_System', 'Beam Expander'):
        def read(folder):
            with Image.open(folder/(name+'.png')) as image:
                return np.asarray(image.convert('RGB'))
        a, b = read(baseline), read(result)
        assert np.array_equal(a, b) and np.array_equal(read(earlier), b) and a.shape == (h, w, 3)
        assert (baseline/(name+'.grid')).read_bytes() == (result/(name+'.grid')).read_bytes()
        def difference(suffix):
            old, new = (np.fromfile(path/(name+suffix), '<f8') for path in [earlier, result])
            assert np.isfinite(old).all() and np.isfinite(new).all()
            return dict(peak=np.abs(old-new).max(), different=int((old != new).sum()),
                        changedBytes=int((np.rint(255*old) != np.rint(255*new)).sum()))
        previous = {s: difference(s) for s in ['.grid', '-0.psf', '-1.psf', '-2.psf']}
        assert all(entry['changedBytes'] == 0 for entry in previous.values())
        differences = []
        for ch in range(3):
            raw = f'{name}-{ch}'
            assert (baseline/(raw+'.psf')).read_bytes() == (result/(raw+'.psf')).read_bytes()
            old, new = (np.fromfile(path/(raw+'.bin'), '<f8') for path in [baseline, result])
            diff = np.abs(old-new)
            assert not diff[2*n:-n].any()
            differences.append(dict(mappingPeakPixels=diff[:2*n].max(), convolutionPeak=diff[2*n:-n].max(),
                                    detectorIntensityPeak=diff[-n:].max()))
        report['capturedImages'][name] = dict(channels=a.size, changedRgbBytesVsBothBuilds=0,
            earlierReleaseRawDifferences=previous, rgbSha256=hashlib.sha256(b.tobytes()).hexdigest(),
            isolatedChange=dict(psfGridIdentical=True, psfSamplesIdentical=True, differences=differences))
    (here/'verification.json').write_text(json.dumps(report, indent=2)+'\n', encoding='utf8')
print(json.dumps(report, indent=2))

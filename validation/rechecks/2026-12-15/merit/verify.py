"""Independent detector reduction. Use the two arrays from verify.ps1 and the archived native grid."""
from pathlib import Path
import gzip
import json
import numpy as np

here = Path(__file__).resolve().parent
native = here.parents[1] / '2026-12-13/step-next'
cases = json.loads((here/'rows.json').read_text(encoding='utf8'))['cases']
freeform, lightning = cases.values()
frames = json.loads((here/'bin/frames.json').read_text(encoding='utf8'))
assert freeform['sourceRays'] == 100000 and freeform['segments'] == 829694
assert freeform['sourceSha256'].lower() == json.loads((native/'trace.json').read_text())['sha256'].lower()
assert [row['Status'] for row in lightning['result']['Rows'][3:]] == ['Unsupported', 'Blocked', 'Blocked', 'Blocked']
assert lightning['result']['TraceCount'] == 0
rows = freeform['result']['Rows']
assert len(rows) == 17 and freeform['result']['Complete'] and freeform['result']['TraceCount'] == 1
assert all(item['exportIdentical'] for item in cases.values())

# Convert 465 nm power using the independent 2-degree observer table.
cie = np.loadtxt(here.parents[3]/'third_party/colorimetry/CIE_xyz_1931_2deg.csv', delimiter=',')
gain = 683 * cie[cie[:, 0] == 465, 2].item()
spatial = np.asarray(frames['spatial'])
ref = np.frombuffer(gzip.decompress((native/'native-original.gz').read_bytes()), dtype='<f8')
assert spatial.size == ref.size == 101**2
flux = spatial.sum() * gain
assert abs(flux - rows[8]['Value']) < 1e-12 and abs(1/flux - rows[9]['Value']) < 1e-12

# Equidistant angular projection has dOmega = sin(r)/r dx dy. Integrate
# directly in Cartesian coordinates instead of the Core polar boundary rule.
nodes, weights = np.polynomial.legendre.leggauss(16)
radius = np.pi / 2
edges = np.linspace(-radius, radius, 102)


def solid_angle(x, y):
    x0, x1 = edges[x:x+2]
    y0, y1 = edges[y:y+2]
    cuts = [x0, x1]
    for limit in [y0, y1]:
        cross = np.sqrt(max(0., radius**2 - limit**2))
        cuts += [a for a in (-cross, cross) if x0 < a < x1]
    angles = np.arcsin(np.array(sorted(set(cuts))) / radius)
    total = 0.
    for t0, t1 in zip(angles[:-1], angles[1:]):
        theta = (t0 + t1 + nodes * (t1 - t0)) / 2
        u = radius * np.sin(theta)
        bound = radius * np.cos(theta)
        lo, hi = np.maximum(y0, -bound), np.minimum(y1, bound)
        depth = np.maximum(0., hi - lo)
        v = lo[:, None] + np.outer(depth, (1 + nodes) / 2)
        density = np.sinc(np.hypot(u[:, None], v) / np.pi)
        total += (t1 - t0) / 4 * np.dot(weights * bound * depth, density @ weights)
    return total


angular = np.asarray(frames['angular']).reshape(101, 101)
y, x = np.nonzero(angular)
solid = np.array([solid_angle(i, j) for j, i in zip(y, x)])
assert np.all(solid > 0)
intensity = angular[y, x] / solid
centres = (edges[1:] + edges[:-1]) * 90 / np.pi
points = np.stack([centres[x], centres[y]], axis=1)
mean = np.average(points, axis=0, weights=intensity)
rms = np.sqrt(np.average(np.sum((points - mean)**2, axis=1), weights=intensity))
assert abs(rms - rows[6]['Value']) < 1e-9
assert [rows[i]['Value'] for i in (12, 14, 16)] == [50, 20, 2]
error = np.abs(spatial - ref/gain)
report = dict(actualLumens=flux, nativeLumens=ref.sum(), deltaLumens=flux-ref.sum(),
              spatialCells=int(spatial.size), peakWatts=error.max(), above1eMinus12Watts=int((error > 1e-12).sum()),
              angularCells=int(angular.size), nonzeroAngularCells=int(x.size),
              quadratureDegrees=rms, coreDegrees=rows[6]['Value'], angularDifferenceDegrees=rms-rows[6]['Value'])
(here/'check.json').write_text(json.dumps(report, indent=2)+'\n', encoding='utf8')
print(report)

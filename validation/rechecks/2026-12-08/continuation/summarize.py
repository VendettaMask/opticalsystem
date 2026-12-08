"""Read raw full-frame evidence; never replace references or change acceptance gates."""
import hashlib
import json
from pathlib import Path
import numpy as np
from PIL import Image
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt

here = Path(__file__).resolve().parent
repo = here.parents[3]
names = ['Binocular_System', 'Beam Expander']
old = repo / 'validation/rechecks/2026-12-06/continuation/final-images'
current = here / 'final-images'
native = repo / 'validation/rechecks/2026-11-29/full-resolution-image/native'

def read(p): return json.loads(p.read_text(encoding='utf-8-sig'))
def write(name, value): (here / name).write_text(json.dumps(value, indent=2, ensure_ascii=False), encoding='utf8')
def pixels(p):
    a = np.asarray(Image.open(p).convert('RGB')).astype(np.int16)
    assert a.shape == (480, 640, 3), (p, a.shape)
    return a
def stats(a, b):
    d = np.abs(a - b)
    peak = int(d.max())
    peaks = np.argwhere(d == peak)
    return dict(maximum=peak, mae=float(d.mean()), right16Mae=float(d[:, -16:].mean()),
                pixelsCompared=640*480, channelsCompared=640*480*3, peakCount=len(peaks),
                peaks=[dict(x=int(x), y=int(y), channel='RGB'[c], actual=int(a[y,x,c]), reference=int(b[y,x,c]))
                       for y,x,c in peaks[:20]])

images = []
fig, axes = plt.subplots(2, 2, figsize=(8, 8), constrained_layout=True)
full, all_axes = plt.subplots(2, 2, figsize=(11, 8), constrained_layout=True)
for row, name in enumerate(names):
    reference_file = native / name / 'photo-on.png'
    reference = pixels(reference_file)
    result = dict(file=name, reference=str(reference_file.relative_to(repo)),
                  referenceSha256=hashlib.sha256(reference_file.read_bytes()).hexdigest(), numericalParityCertified=False)
    for column, (folder, label) in enumerate([(old, 'Before'), (current, 'Current')]):
        image = pixels(folder / (name + '.png'))
        result[label.lower()] = stats(image, reference)
        difference = np.abs(image-reference).max(axis=2)
        artist = axes[row,column].imshow(difference[:,-32:], vmin=0, vmax=255, aspect='auto',
                                        cmap='magma', extent=[607.5,639.5,479.5,-.5])
        axes[row,column].set_title(f'{name} / {label} / max {result[label.lower()]["maximum"]}')
        axes[row,column].set_xlabel('Detector x (detail view only)')
        axes[row,column].set_ylabel('Detector y')
        whole = all_axes[row,column].imshow(difference, vmin=0, vmax=255, cmap='magma')
        all_axes[row,column].set_title(f'{name} / {label}')
        all_axes[row,column].set_xlabel('Detector x'); all_axes[row,column].set_ylabel('Detector y')
    images.append(result)
fig.colorbar(artist, ax=axes, label='Maximum absolute RGB channel difference (0..255)')
fig.suptitle('640 x 480 full-frame comparison; unchanged original 32/32 sampling')
fig.savefig(here/'edge-before-current.png', dpi=160); plt.close(fig)
full.colorbar(whole, ax=all_axes, label='Maximum absolute RGB channel difference (0..255)')
full.suptitle('Every detector pixel retained; original Zemax reference')
full.savefig(here/'full-difference-before-current.png', dpi=160); plt.close(full)
write('image-before-current.json', images)

convergence = []
for name in names:
    actual = pixels(current/(name+'.png'))
    previous = None; rows = []
    peak = images[names.index(name)]['current']['peaks'][0]
    for factor in (1,2,4):
        reference = pixels(here/'native-source-convergence'/name/f'source-x{factor}.png')
        rows.append(dict(sourceOversampling=factor, pupil=32, psf=32*factor,
                         productAgainstThisDiagnostic=stats(actual, reference),
                         adjacentNativeDifference=None if previous is None else stats(reference,previous),
                         nativeAtOriginalPeak=reference[peak['y'],peak['x']].tolist(),
                         replacesOriginalReference=False))
        previous = reference
    convergence.append(dict(file=name, rows=rows, referenceConvergenceCertified=False))
write('source-convergence-complete.json', convergence)

audit = read(current/'nsc-import-audit.json')
blocked = [r for r in audit if r.get('mode')=='NSC' and not r.get('CanApply')]
write('remaining-25-ledger.json', blocked)
lines = ['# 剩余纯非序列原件', '',
         '当前可完整执行 39/64，25 份仍受物理／几何／原生记录限制。导入通过与数值认证分开统计。', '',
         '| 文件 | 仍阻断的原因 |', '| --- | --- |']
for r in blocked:
    lines.append('| '+r['file'].replace('\\','/')+' | '+'；'.join(b['Message'] for b in r['blocking']).replace('|','／')+' |')
(here/'remaining-25-ledger.md').write_text('\n'.join(lines)+'\n', encoding='utf8')
write('summary.json', dict(date='2026-12-08', sourceFilesAudited=len(audit),
      pureNscCount=sum(r.get('mode')=='NSC' for r in audit),
      applicablePureNsc=sum(r.get('mode')=='NSC' and r.get('CanApply') for r in audit),
      remainingUnsupported=len(blocked),allSourceBytesPreserved=all(r.get('bytesPreserved') for r in audit),
      images=images,completeUserRequest=False))
print(json.dumps(dict(images=images, convergence=convergence), indent=2))

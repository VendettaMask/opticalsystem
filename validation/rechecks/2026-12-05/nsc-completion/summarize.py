from pathlib import Path
import json,xml.etree.ElementTree as ET
import numpy as np
from PIL import Image
import matplotlib
matplotlib.use('Agg')
import matplotlib.pyplot as plt

folder=Path(__file__).resolve().parent
repo=folder.parents[3]
audit=json.loads((folder/'final-images/nsc-import-audit.json').read_text())
previous=json.loads((folder.parent/'software-repair/nsc-import-audit.json').read_text())
old={r['file']:r for r in previous}
rows=[]
for row in audit:
    if row['mode']!='NSC' or old[row['file']]['CanApply']:continue
    rows.append(dict(file=row['file'],importBefore=old[row['file']]['CanApply'],importNow=row['CanApply'],
        sourceBytesPreserved=row['bytesPreserved'],objects=row['objects'],mapped=row['mapped'],
        blockers=row['blocking'],nativeNumericalParity='NOT CERTIFIED',
        functionalEditFullGeometryTraceReopen='validated' if row['CanApply'] else 'blocked'))
(folder/'remaining-29-ledger.json').write_text(json.dumps(rows,indent=2,ensure_ascii=False),encoding='utf8')
images=json.loads((folder/'final-images/image-comparison.json').read_text())
fig,axes=plt.subplots(2,2,figsize=(13,7),constrained_layout=True)
for i,n in enumerate(['Binocular_System','Beam Expander']):
    native=np.asarray(Image.open(folder.parents[1]/'2026-11-29/full-resolution-image/native'/n/'photo-on.png').convert('RGB')).astype(int)
    for j,(label,file) in enumerate([('Before',folder.parent/'software-repair'/(n+'.png')),('Current',folder/'final-images'/(n+'.png'))]):
        actual=np.asarray(Image.open(file).convert('RGB')).astype(int);diff=abs(actual-native)
        edge=diff[:,-32:,:].max(axis=2).T
        im=axes[i,j].imshow(edge,origin='lower',extent=[-.5,479.5,607.5,639.5],vmin=0,vmax=184,cmap='magma',aspect='auto')
        axes[i,j].set_title(f'{n} - {label}: full-frame max {diff.max()}')
        axes[i,j].set_xlabel('Original image row');axes[i,j].set_ylabel('Original image column')
fig.colorbar(im,ax=axes.ravel().tolist(),label='Maximum absolute RGB channel error (0-255)')
fig.suptitle('Full 640 x 480 comparison retained; right 32 columns shown. Peaks remain unresolved.')
fig.savefig(folder/'edge-before-current.png',dpi=150);plt.close(fig)

namespace={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
latest={}
for file in sorted(folder.glob('*.trx'),key=lambda p:p.stat().st_mtime):
    for row in ET.parse(file).findall('.//t:UnitTestResult',namespace):
        latest[row.attrib['testName']]=dict(outcome=row.attrib['outcome'],run=file.name)
(folder/'latest-test-results.json').write_text(json.dumps(latest,indent=2))
summary=dict(originals=len(audit),pure=sum(r['mode']=='NSC' for r in audit),
    pureApplicable=sum(r['mode']=='NSC' and r['CanApply'] for r in audit),
    remaining=sum(r['mode']=='NSC' and not r['CanApply'] for r in audit),mapped=sum(r['mapped'] for r in audit),
    sourceBytesPreserved=all(r['bytesPreserved'] for r in audit),newlyApplicable=[r['file'] for r in rows if r['importNow']],
    imageErrors=[{k:v for k,v in r.items() if k in ['Name','maximum','mae','right16Mae','peaks']} for r in images],
    latestTests={s:sum(r['outcome']==s for r in latest.values()) for s in set(r['outcome'] for r in latest.values())})
(folder/'summary.json').write_text(json.dumps(summary,indent=2))
print(json.dumps(summary,indent=2))

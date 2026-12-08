import json
from pathlib import Path
import numpy as np
from PIL import Image
here=Path(__file__).resolve().parent
def pixels(p):return np.asarray(Image.open(p).convert('RGB')).astype('int16')
records=[]
for pattern in ('white','edge-coded'):
    for scale in ('.998','1.0','1.002'):
        tag=pattern+'-'+('0'+scale if scale.startswith('.') else scale)
        a=pixels(here/'native-raster'/(tag+'.png'));b=pixels(here/'native-raster-none'/(tag+'.png'))
        delta=np.abs(a-b);where=np.argwhere(delta==delta.max())
        rows=[]
        for y in (0,1,239,240,478,479):
            rows.append(dict(y=y,geometric=a[y,[0,1,2,319,320,637,638,639]].tolist(),none=b[y,[0,1,2,319,320,637,638,639]].tolist()))
        records.append(dict(tag=tag,maximumGeomVsNone=int(delta.max()),mae=float(delta.mean()),rows=rows))
(here/'native-raster-diagnostics.json').write_text(json.dumps(records,indent=2),encoding='utf8')
for r in records:
    print(r['tag'],'max geom/none',r['maximumGeomVsNone'],'mae',r['mae'])
    for row in r['rows'][2:4]:print(row)

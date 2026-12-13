"""Fit diagnostic inverse-grid coordinates against the native 64-period pixel-code captures."""
from pathlib import Path
import json
import numpy as np
from PIL import Image

repo=Path(__file__).resolve().parents[6]
accuracy=repo/'validation/rechecks/2026-12-12/accuracy'
native=repo/'validation/rechecks/2026-11-29/full-resolution-image/native'
yy,xx=np.indices((480,640))
output={}
for name in ('Binocular_System','Beam Expander'):
    channels=[]
    for channel in range(3):
        raw=np.fromfile(accuracy/'interior/bin/data'/f'{name}-{channel}.bin',dtype='<f8')
        grid=raw[:xx.size*2].reshape(480,640,2)
        cx=np.asarray(Image.open(native/name/'code-x-code.png').convert('RGB'))[:,:,channel]
        cy=np.asarray(Image.open(native/name/'code-y-code.png').convert('RGB'))[:,:,channel]
        sx=xx+((cx-1)//4-xx+32)%64-32
        sy=yy+((cy-1)//4-yy+32)%64-32
        valid=(cx>0)&(cy>0)&(sx>=0)&(sx<640)&(sy>=0)&(sy<480)
        A=np.column_stack([np.ones(valid.sum()),grid[:,:,0][valid],grid[:,:,1][valid]])
        fits={}
        for name_axis,target in (('sourceX',sx[valid]),('sourceY',sy[valid])):
            beta=np.linalg.lstsq(A,target,rcond=None)[0]
            residual=target-A@beta
            fits[name_axis]=dict(offset=float(beta[0]),gridX=float(beta[1]),gridY=float(beta[2]),
                                 rms=float(np.sqrt(np.mean(residual**2))),
                                 absoluteResidual95=float(np.quantile(abs(residual),.95)))
        channels.append(dict(channel='RGB'[channel],validPixels=int(valid.sum()),fits=fits))
    output[name]=channels
(Path(__file__).resolve().parent/'coordinate-fit.json').write_text(json.dumps(output,indent=2),encoding='utf8')
print(json.dumps(output,indent=2))

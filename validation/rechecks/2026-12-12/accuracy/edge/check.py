"""Full-raster diagnostic. A larger-detector check never replaces the original reference."""
import json
from pathlib import Path
import numpy as np
from PIL import Image

here=Path(__file__).resolve().parent
root=here.parents[2]
repo=root.parents[1]
def arr(file):
    return np.asarray(Image.open(file).convert("RGB"),dtype=np.int16)
def stats(delta):
    y,x,ch=np.unravel_index(delta.argmax(),delta.shape)
    return dict(n=int(delta.size),maximum=int(delta.max()),mae=float(delta.mean()),peak=[int(x),int(y),"RGB"[ch]],
                changedPixels=int(np.count_nonzero(np.any(delta!=0,axis=2))))
source=arr(next((repo/"src/OpticalSystemDesign.App/Assets/SequentialExamples").rglob("Demo picture -  640 x 480.bmp")))
y,x=np.indices((480,640))
out=[]
for name,probes in [("Binocular_System",[(638,245),(478,340),(320,0)]),("Beam Expander",[(639,204),(639,206),(172,334)])]:
    lens=root/"2026-11-29/full-resolution-image/native"/name
    detector=root/"2026-11-29/image-right-edge"/name
    core=arr(root/"2026-12-08/remaining-24/final-images"/(name+".png"))
    none=arr(lens/"photo-none.png")
    native=arr(lens/"photo-on.png")
    explicit=arr(detector/"native-640.png")
    expanded=arr(detector/"native-704.png")
    assert native.shape==core.shape==explicit.shape==none.shape==(480,640,3)
    assert expanded.shape==(544,704,3)
    codes=np.stack([arr(lens/f"code-{axis}-code.png")for axis in "xy"],axis=3)
    # Compare every original detector center with the corresponding physical
    # position from the independent 704x544 fixed-pitch diagnostic.
    sensitivity=stats(abs(explicit-expanded[y+32,x+32]))
    report=dict(name=name,all640x480vsOriginal=stats(abs(core-native)),nativeAutoVsExplicit=stats(abs(native-explicit)),
                nativeSizeSensitivityOnly=sensitivity,points=[])
    for i,wave in enumerate([.606,.535,.465]):
        g=np.fromfile(here/"obj/maps"/f"{name}-{wave}.bin",dtype="<f8").reshape(480,640,2)
        c=codes[:,:,i,:]
        present=np.all(c>0,axis=2)
        pred=np.floor(g+.5).astype(int)
        # Independent native coordinate codes repeat every 64 source pixels.
        # Unwrap to the nearest branch, then check against the original bitmap.
        dec=c//4
        xp,yp=np.moveaxis(pred+((dec-pred+32)%64-32),2,0)
        inferred=present&(xp>=0)&(xp<640)&(yp>=0)&(yp<480)
        check=abs(none[:,:,i][inferred]-source[yp[inferred],xp[inferred],i])
        report.setdefault("codeChecks",[]).append(dict(channel="RGB"[i],inBounds=int(inferred.sum()),
            outOfRange=int((present&~inferred).sum()),noSignal=int((~present).sum()),maxVsPhotoNone=int(check.max())))
        for col,row in probes:
            point=dict(x=col,y=row,channel="RGB"[i],sourceContinuous=g[row,col].tolist(),sourceNearest=pred[row,col].tolist(),
                       nativeCodeModulo64=dec[row,col].tolist() if present[row,col] else None,
                       unwrappedIfInBounds=[int(xp[row,col]),int(yp[row,col])] if inferred[row,col] else None,
                       sourceValueAtUnwrapped=int(source[yp[row,col],xp[row,col],i]) if inferred[row,col] else None,
                       nativeNone=int(none[row,col,i]),nativeOn=int(native[row,col,i]),core=int(core[row,col,i]),
                       nativeExplicit=int(explicit[row,col,i]),nativeExpandedSameLocation=int(expanded[row+32,col+32,i]))
            report["points"].append(point)
    out.append(report)
(here/"source-grid-check.json").write_text(json.dumps(out,indent=2),encoding="utf8")

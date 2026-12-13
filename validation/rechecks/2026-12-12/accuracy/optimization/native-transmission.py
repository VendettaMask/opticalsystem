"""Axial five millimetre controls. No production code uses this script or the resulting data."""
from pathlib import Path
import json,sys
root=Path(__file__).resolve().parents[5];out=Path(__file__).resolve().parent
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY);app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if not app or not app.IsValidLicenseForAPI: raise RuntimeError('No independent API license')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    s.LoadFile(str(out/'paraxial-4.zmx'),False)
    rows=[]
    for glass in ('N-BK7','F2','N-SF6'):
        for i in (1,2):s.LDE.GetSurfaceAt(i).Material=glass
        for w in (.43,.47,.5,.507,.52,.542,.546,.55,.564,.58,.603,.625,.646,.674):
            s.SystemData.Wavelengths.GetWavelength(1).Wavelength=w
            trace=s.Tools.OpenBatchRayTrace()
            try:
                powers=[]
                for i in (1,2):
                    result=trace.SingleRayNormPolFull(api.Tools.RayTrace.RaysType.Real,1.,0.,0.,0.,i,1,0.,0.,0.,0.,*([0.]*6),0,*([0.]*13))
                    if not result[0] or result[1]:raise RuntimeError(str(result))
                    powers.append(float(result[-1]))
                row=dict(glass=glass,wave=w,p1=powers[0],p2=powers[1],ratio=powers[1]/powers[0])
                rows.append(row)
            finally:
                trace.Close()
        print(glass,len(rows),flush=True)
    (out/'native-transmission.json').write_text(json.dumps(rows,indent=2)+'\n',encoding='utf8')
finally:
    if app is not None:app.CloseApplication()

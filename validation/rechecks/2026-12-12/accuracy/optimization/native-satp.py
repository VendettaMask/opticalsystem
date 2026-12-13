"""Independent SATP 4 capture through an owned, invisible OpticStudio session."""
import sys, json, hashlib
from pathlib import Path
root = Path(__file__).resolve().parents[5]
out = Path(__file__).resolve().parent
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
from System import Enum
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if not app or not app.IsValidLicenseForAPI: raise RuntimeError('license not available')
    app.ShowChangesInUI=False
    s=app.PrimarySystem
    records=[]
    for index,(distance,fstop,stop,glass) in enumerate([(1e10,4,1,''),(200,4,1,''),(200,8,2,''),(100,4,1,''),(200,4,2,'N-BK7')]):
        s.New(False)
        l=s.LDE
        a=s.SystemData.Aperture
        l.GetSurfaceAt(0).Thickness=distance
        first=l.GetSurfaceAt(1)
        first.Radius=60
        first.Thickness=5
        first.Material='N-BK7'
        second=l.InsertNewSurfaceAt(2)
        second.Radius=-50
        second.Thickness=65
        if glass: second.Material=glass
        l.GetSurfaceAt(stop).IsStop=True
        a.ApertureType=Enum.ToObject(a.ApertureType.GetType(),4)
        a.ApertureValue=fstop
        path=out/f'paraxial-{index}.zmx'
        s.SaveAs(str(path))
        raw=path.read_bytes()
        content=raw.decode('utf-16' if raw.startswith((b'\xff\xfe',b'\xfe\xff')) else 'utf8')
        def operand(code,surf=0,wave=0,py=0.):
            return float(s.MFE.GetOperandValue(getattr(api.Editors.MFE.MeritOperandType,code),surf,wave,0.,0.,0.,py,0.,0.))
        row=dict(file=path.name, sha256=hashlib.sha256(raw).hexdigest(), distance=distance, aperture=str(a.ApertureType), fstop=a.ApertureValue, stop=stop, glass=glass,
            header=[line for line in content.splitlines() if line.startswith(('FNUM','ENPD','OBNA','FLOA','PFNO'))],
            epdi=operand('EPDI'), efla=operand('EFFL'), height1=operand('PARY',1,1,1.), height2=operand('PARY',2,1,1.), marginalY=operand('REAY',1,1,1.))
        print(row,flush=True)
        records.append(row)
        (out/'native-satp.json').write_text(json.dumps(records,indent=2)+'\n',encoding='utf8')
finally:
    if app is not None:app.CloseApplication()

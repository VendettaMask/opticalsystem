"""F/# controls, read independently on the original pre-captured optics."""
from pathlib import Path
import json,sys
root=Path(__file__).resolve().parents[5];out=Path(__file__).resolve().parent
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY);app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if not app or not app.IsValidLicenseForAPI: raise RuntimeError('No independent API license')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    rows=[]
    for i in range(5):
        f=out/f'paraxial-{i}.zmx'
        s.LoadFile(str(f),False)
        def get(op):return float(s.MFE.GetOperandValue(getattr(api.Editors.MFE.MeritOperandType,op),0,0,0.,0.,0.,0.,0.,0.))
        row=dict(file=f.name,**{op:get(op) for op in ('WFNO','ISNA','ISFN','EPDI','TFNO','SFNO')})
        print(row,flush=True);rows.append(row)
    (out/'native-fnumbers.json').write_text(json.dumps(rows,indent=2)+'\n',encoding='utf8')
finally:
    if app is not None:app.CloseApplication()

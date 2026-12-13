"""Read signed paths and incident rays across submerged stops in an independent session."""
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
    s.LoadFile(str(out/'paraxial-4.zmx'),False)
    for py in (0.,.25,.50,.75,1.,-1.):
        def get(op,i,j=1):
            return float(s.MFE.GetOperandValue(getattr(api.Editors.MFE.MeritOperandType,op),i,j,0.,0.,0.,py,0.,0.))
        row=dict(py=py,segment12=get('PLEN',1,2),segment23=get('PLEN',2,3),
                 samples=[dict(i=i,**{op:get(op,i) for op in ('REAY','REAZ','REAB','REAC','OPTH')}) for i in (1,2,3)])
        print(row,flush=True);rows.append(row)
    (out/'native-reference.json').write_text(json.dumps(rows,indent=2)+'\n',encoding='utf8')
finally:
    if app is not None:app.CloseApplication()

"""Probe the real SATP/APER table and registered operand availability with a hidden, owned system."""
from pathlib import Path
import sys,json,hashlib
root=Path(__file__).resolve().parents[5]
out=Path(__file__).resolve().parent
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if not app or not app.IsValidLicenseForAPI: raise RuntimeError('No independent license')
    app.ShowChangesInUI=False
    s=app.PrimarySystem
    s.LoadFile(str(out/'paraxial-1.zmx'),False)
    m=s.MCE
    m.AddConfiguration(False)
    for i,(op,vals) in enumerate([('SATP',(1.,4.)),('APER',(4.,4.))]):
        row=m.AddOperand() if i else m.GetOperandAt(1)
        changed=row.ChangeType(getattr(api.Editors.MCE.MultiConfigOperandType,op))
        print(op,changed,row.Type,row.TypeName,flush=True)
        for j,val in enumerate(vals):
            cell=row.GetOperandCell(j+1)
            print(str(cell.DataType),flush=True)
            if 'Integer' in str(cell.DataType):cell.IntegerValue=int(val)
            else:cell.DoubleValue=val
    result={'configurations':[],'availability':{}}
    for j in (1,2):
        m.SetCurrentConfiguration(j)
        ap=s.SystemData.Aperture
        epdi=s.MFE.GetOperandValue(api.Editors.MFE.MeritOperandType.EPDI,0,0,0.,0.,0.,0.,0.,0.)
        result['configurations'].append(dict(configuration=j,kind=str(ap.ApertureType),value=ap.ApertureValue,epdi=epdi))
    f=out/'satp-mce.zmx'
    s.SaveAs(str(f))
    result['sha256']=hashlib.sha256(f.read_bytes()).hexdigest()
    result['records']=[line for line in f.read_text(encoding='utf-16').splitlines() if line.startswith(('MNUM','APER','SATP','FNUM'))]
    row=s.MFE.GetOperandAt(1)
    names={str(typ) for typ in row.AvailableOperandTypes()}
    for code in ['EPDI','OGSS','SPHD','BIPF','COSA','HACG','QOAC','TRAN']:
        record={'inAvailableList':code in names}
        try:
            record['changed']=row.ChangeType(getattr(api.Editors.MFE.MeritOperandType,code))
            record['actual']=str(row.Type)
            record['label']=row.TypeName
        except Exception as exc:record['error']=str(exc)[:180]
        result['availability'][code]=record
    print(result)
    (out/'native-satp-mce.json').write_text(json.dumps(result,indent=2,ensure_ascii=False)+'\n',encoding='utf8')
finally:
    if app is not None:app.CloseApplication()

"""Save single-case source variants and sample them via a new, owned ZOS-API server."""
import hashlib,json,math,re,sys,tempfile,time
from pathlib import Path

sys.dont_write_bytecode=True
g=Path(__file__).resolve().parent
root=g.parents[4]
src=root/'src/OpticalSystemDesign.App/Assets/SequentialExamples/Birefringent prisms/Birefringent cube.zmx'
raw=src.read_bytes()
source=raw.decode('utf-16' if raw[:2]==b'\xff\xfe' else 'utf-8-sig')
digest=lambda b:hashlib.sha256(b).hexdigest()
cases=[
    (20,50,45,100),(8,50,45,100),(16,50,45,100),(27,50,45,100),
    (20,25,45,100),(20,75,45,100),(20,50,30,100),(20,50,60,100),
    (20,50,-45,100),(20,50,45,150),(20,50,45,65),(10,42,38,80)
]
def prescription(epd,t,a,f):
    text=source.replace('ENPD 20\n',f'ENPD {epd}\n',1).replace('  DISZ 50\n',f'  DISZ {t}\n',1)
    if a!=45:
        text=re.sub(r'(?m)^  PARM 3 [^\n]*',f'  PARM 3 {math.sin(math.radians(a)):.17g}',text,count=1)
        text=re.sub(r'(?m)^  PARM 4 [^\n]*',f'  PARM 4 {math.cos(math.radians(a)):.17g}',text,count=1)
    text=text.replace('  PARM 1 100\n',f'  PARM 1 {f}\n',1).replace('  DISZ 100\n',f'  DISZ {f}\n',1)
    assert f'ENPD {epd}\n' in text and f'  DISZ {t}\n' in text and f'  PARM 1 {f}\n' in text
    return text

source=source.replace('\r\n','\n')
report=dict(inputSha256=digest(raw),results=[])
controls=g/'obj/plate'
controls.mkdir(exist_ok=True,parents=True)
for j,test in enumerate(cases):
    data=prescription(*test).encode('utf-16')
    (controls/f'plate{j}.zmx').write_bytes(data)
    report['results'].append(dict(id=j,epd=test[0],thickness=test[1],axisDegrees=test[2],f=test[3],sha256=digest(data)))
if '--generate' in sys.argv:sys.exit(0)
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi, DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System,clr
def ids():return [p.Id for p in System.Diagnostics.Process.GetProcessesByName('OpticStudio')]
def capture(s,folder):
    first=next(m for m in clr.GetClrType(api.Editors.LDE.ILensDataEditor).GetMethods() if m.Name=='GetFirstOrderData')
    names=[v.Name for v in first.GetParameters()]
    for row in report['results']:
        name=f"plate{row['id']}.zmx"
        path=folder/name
        path.write_bytes((controls/name).read_bytes())
        if not s.LoadFile(str(path),False):raise RuntimeError(name)
        assert s.MCE.NumberOfConfigurations==2
        row['configurations']=[]
        for config in (1,2):
            s.MCE.SetCurrentConfiguration(config)
            assert s.MCE.CurrentConfiguration==config
            first=s.LDE.GetFirstOrderData(0.,0.,0.,0.,0.)
            val=dict(zip(names,first))
            val['EFFL']=s.MFE.GetOperandValue(api.Editors.MFE.MeritOperandType.EFFL,2,0,0.,0.,0.,0.,0.,0.)
            val['thickness']=s.LDE.GetSurfaceAt(2).Thickness
            val['epd']=s.SystemData.Aperture.ApertureValue
            assert val['thickness']==row['thickness'] and val['epd']==row['epd']
            row['configurations'].append(val)
        print(row['id'],row['configurations'][1],flush=True)
        (g/'plate-native.json').write_text(json.dumps(report,indent=2),encoding='utf-8')

with tempfile.TemporaryDirectory(prefix='temporary-',dir=controls) as td:
    print('Before',ids(),flush=True)
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No independent license')
        print('After create',ids(),flush=True)
        app.ShowChangesInUI=False
        capture(app.PrimarySystem,Path(td))
    finally:
        if app is not None:app.CloseApplication()
        time.sleep(1)
        print('After CloseApplication',ids(),flush=True)
assert src.read_bytes()==raw

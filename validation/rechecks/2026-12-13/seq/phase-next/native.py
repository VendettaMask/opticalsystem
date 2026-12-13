"""Capture complete ray controls in an owned, temporary ZOS-API instance."""
import json,hashlib,sys,tempfile,time
from pathlib import Path
here=Path(__file__).resolve().parent
root=here.parents[4]
source=here.parent/'geometry/obj/604-1.zmx'
raw=source.read_bytes()
text=raw.decode('utf-16' if raw.startswith(b'\xff\xfe') else 'utf-8-sig').replace('\r\n','\n')
sha=lambda b:hashlib.sha256(b).hexdigest()
planes=[0,.1,.25,.50,.7,.75,.925,1,1.2]
def train(distance, mode=1, diameter=34, f=100):
    z=text.split('SURF 0\n')[0].replace('FLOA\n',f'ENPD {diameter}\n')
    stop='  STOP\n'
    z+=f"""SURF 0
  TYPE STANDARD
  CURV 0.0
  DISZ {f}
SURF 1
{stop if distance==0 else ''}  TYPE PARAXIAL
  CURV 0.0
  PARM 1 {f}
  PARM 2 {mode}
  DISZ {distance*f}
  DIAM 80 0 0 0 1 ""
SURF 2
{stop if distance else ''}  TYPE STANDARD
  CURV 0.0
  DISZ 10
  DIAM 80 0 0 0 1 ""
SURF 3
  TYPE STANDARD
  CURV 0.0
  DISZ 0
  DIAM 80 0 0 0 1 ""
BLNK
MNUM 1 1
"""
    return z.encode('utf-16')
cases=[('original',raw),('mode3',text.replace('  PARM 2 1\n','  PARM 2 3\n',1).encode('utf-16'))]
cases.extend((f'stop-{i}',train(d)) for i,d in enumerate(planes))
cases.extend([('stop-0.7m3',train(.7,3)),('stop-0.7d',train(.7,1,10)),('stop-0.7f',train(.7,1,34,85))])
controls=here/'obj/inputs'
controls.mkdir(parents=True,exist_ok=True)
for name,b in cases:(controls/f'{name}.zmx').write_bytes(b)
if '--generate' in sys.argv:sys.exit(0)
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
def ids():return [p.Id for p in System.Diagnostics.Process.GetProcessesByName('OpticStudio')]
def capture(s,folder):
    out=[]
    codes=['REAX','REAY','REAA','REAB','REAC','OPTH']
    operands=[getattr(api.Editors.MFE.MeritOperandType,key) for key in codes]
    pupils=[(0,0),(.125,0),(.25,0),(.5,0),(.75,0),(1,0),(0,1),(0,-1),(.5,.25),(.5,-.25),(.8,.6),(.8,-.6),(-.5,.25)]
    for name,data in cases:
        path=folder/f'{name}.zmx'
        path.write_bytes(data)
        if not s.LoadFile(str(path),False):raise RuntimeError(name)
        at=s.LDE.GetSurfaceAt
        first=at(1)
        mode=first.GetSurfaceCell(api.Editors.LDE.SurfaceColumn.Par2).IntegerValue
        row=dict(name=name,sha256=sha(data),f=at(0).Thickness,mode=mode,distance=first.Thickness,
            stop=s.LDE.StopSurface,fields=s.SystemData.Fields.NumberOfFields,rays=[])
        for field in (0.,.25,.5,19/27,1.,-1.):
            for x,y in pupils:
                values=[s.MFE.GetOperandValue(op,1,2,0.,field,x,y,0.,0.) for op in operands]
                row['rays'].append(dict(hy=field,x=x,y=y,**dict(zip(codes,values))))
        r,c=row['rays'][-21],row['rays'][-26]
        print(name,row['stop'],row['mode'],row['f'],c['REAY'],r['REAX'],r['REAY'],
              r['OPTH']-c['OPTH']-c['REAB']*(r['REAY']-c['REAY']),flush=True)
        out.append(row)
        (here/'native.json').write_text(json.dumps(out,indent=1,allow_nan=False),encoding='utf-8')
with tempfile.TemporaryDirectory(prefix='native-',dir=controls) as temp:
    print('Before',ids(),flush=True)
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No independent license')
        print('After create',ids(),flush=True)
        app.ShowChangesInUI=False
        capture(app.PrimarySystem,Path(temp))
    finally:
        if app is not None:app.CloseApplication()
        time.sleep(3)
        print('After CloseApplication',ids(),flush=True)
assert source.read_bytes()==raw

"""Observe surface-one phase with the *same physical rays* in multiple pupil charts."""
from pathlib import Path
import sys,json,hashlib,time,tempfile,math
here=Path(__file__).resolve().parent
root=here.parents[4]
src=here.parent/'geometry/obj/604-1.zmx'
raw=src.read_bytes()
digest=lambda b:hashlib.sha256(b).hexdigest()
assert digest(raw)==json.loads((here.parent/'phase-next/native.json').read_bytes())[0]['sha256']
text=raw.decode('utf-16' if raw.startswith(b'\xff\xfe') else 'utf-8-sig').replace('\r\n','\n')
def prescription(mode,aim,front=False):
    z=text.replace('  PARM 2 1\n',f'  PARM 2 {mode}\n',1)
    if not aim:z=z.replace('RAIM 0 1 ','RAIM 0 0 ',1)
    if front:z=z.replace('FLOA\n','ENPD 90\n',1).replace('  STOP\n','',1).replace('SURF 1\n','SURF 1\n  STOP\n',1)
    return z.encode('utf-16')
cases={'source':raw,'mode3':prescription(3,True),'direct':prescription(1,False),
       'direct3':prescription(3,False),'entrance':prescription(1,False,True)}
obj=here/'obj'
obj.mkdir(exist_ok=True)
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
ids=lambda:[p.Id for p in System.Diagnostics.Process.GetProcessesByName('OpticStudio')]
fields=[1.,-1.,.5]
endpoints=[(0.,0.),(.5,0.),(1.,0.),(0.,1.),(0.,-1.),(.8,.6),(.8,-.6),(.5,.25),(.5,-.25)]
paths=[(1.,1.,0.),(1.,.8,-.6),(1.,.8,.6),(.5,.5,.25),(1.,0.,1.)]
def capture(s,folder):
    report={}
    targets={}
    keys=['REAX','REAY','REAZ','REAA','REAB','REAC','OPTH']
    op={k:getattr(api.Editors.MFE.MeritOperandType,k) for k in keys}
    def sample(f,x,y,surf=1,names=keys):
        return [s.MFE.GetOperandValue(op[k],surf,2,0.,f,x,y,0.,0.) for k in names]
    def physical(f,x,y,basis):
        (a,b),(c,d),(u,v)=basis
        # No powered interface precedes the thin lens. Without stop aiming the
        # collimator plane coordinates are affine in normalized pupil coordinates.
        determinant=(c-a)*(v-b)-(d-b)*(u-a)
        if abs(determinant)<1e-12: raise RuntimeError('degenerate pupil')
        return (0.5*((x-a)*(v-b)-(y-b)*(u-a))/determinant,
                0.5*((y-b)*(c-a)-(x-a)*(d-b))/determinant)
    for name,payload in cases.items():
        path=folder/(name+'.zmx')
        path.write_bytes(payload)
        if not s.LoadFile(str(path),False):raise RuntimeError(name)
        at=s.LDE.GetSurfaceAt
        mode=at(1).GetSurfaceCell(api.Editors.LDE.SurfaceColumn.Par2).IntegerValue
        row=dict(mode=mode,stop=s.LDE.StopSurface,aim=str(s.SystemData.RayAiming.RayAiming),
                 hash=digest(payload),wavelength=s.SystemData.Wavelengths.GetWavelength(2).Wavelength,
                 f=at(0).Thickness,keys=keys,fields=[])
        print(name,mode,row['stop'],row['aim'],flush=True)
        for f in fields:
            basis=[sample(f,x,y,names=keys[:2]) for x,y in ((0.,0.),(.5,0.),(0.,.5))]
            data=dict(field=f,basis=basis,rays=[])
            for k,(x,y) in enumerate(endpoints):
                p=(x,y) if name in ('source','mode3') else physical(f,*targets[f,k][:2],basis)
                ray=sample(f,*p)
                if name=='source':targets[f,k]=ray
                image=sample(f,*p,surf=s.LDE.NumberOfSurfaces-1)
                data['rays'].append(dict(pupil=p,first=ray,final=image))
            row['fields'].append(data)
            c=data['rays'][0]['first']
            maximum=max(math.dist(t['first'][:3],targets[f,k][:3]) for k,t in enumerate(data['rays']))
            error=max(abs(t['first'][6]-c[6]-sum((t['first'][j]-c[j])*c[j+3] for j in range(3))) for t in data['rays'])
            print('field',f,'maximum coordinate mismatch',maximum,'maximum phase residual mm',error,flush=True)
        report[name]=row
        (here/'native.json').write_text(json.dumps(report,indent=1,allow_nan=False),encoding='utf8')
        if name=='source':
            curves=[]
            for f,x,y in paths:
                points=[sample(f,x*i/128,y*i/128,names=['REAX','REAY','OPTH']) for i in range(129)]
                curves.append(dict(hy=f,px=x,py=y,points=points))
            (here/'paths.json').write_text(json.dumps(curves,allow_nan=False),encoding='utf8')
print('Before',ids(),flush=True)
with tempfile.TemporaryDirectory(prefix='native-',dir=obj) as folder:
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No independent license')
        print('Started',ids(),flush=True)
        app.ShowChangesInUI=False
        capture(app.PrimarySystem,Path(folder))
    finally:
        if app is not None:app.CloseApplication()
        time.sleep(3); print('After CloseApplication',ids(),flush=True)
assert src.read_bytes()==raw

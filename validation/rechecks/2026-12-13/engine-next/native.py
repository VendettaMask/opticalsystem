"""Generate the frozen Freeform Z inputs, optionally recapturing OpticStudio traces."""
import hashlib, json, re, sys, struct
from pathlib import Path
here=Path(__file__).resolve().parent
assets=here.parents[3]/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'
folder=here/'bin'
folder.mkdir(exist_ok=True)
raw=(assets/'Scattering/Tabular BSDF scattering surface.ZMX').read_bytes()
data=raw.decode('utf-16' if raw.startswith(b'\xff\xfe') else 'utf-8-sig')
header=data.split('  NSOH ')[0]
end=data[data.rindex('  DISZ 0',0,data.index('SURF 2')):]
header=re.sub('NSCD .*','NSCD 100 2000 0 1E-6 5 1E-6 1 0 0 0 0 1 1000000 0 2',header)
def row(kind,z,material,values,tilt=0,x=0):
    head=f'  NSOH NSC_{kind} 0 0 \n  NSOA 0 ""\n  NSCS 4 0 0 0 2 0 0 0 1 0 0\n  NSOP {x} 0 {z} 0 {tilt} 0 {material}\n'
    return head+''.join(f'  NSOD {i} {k:.12E} 0 0 1 0 0 ""\n'for i,k in enumerate(values,1))
def profile(z,h,m,r=3):
    return row('SPLZ',z,m,[5,1,*[k for j in range(5) for k in (h*j/4,r)]])
def detector(z):
    return row('DETE',z,'ABSORB',[8,8,21,21,0,2,0,0,0,0,0,-90,90,-90,90,0,0])
def src(z,t=0):
    return row('SRAY',z,'',[1,1,1,1,0,0,0,0,0],t,.2)
base=profile(0,2,'N-BK7')+profile(0,5,'',2)
cases={
    'monitor':src(-1)+base+detector(3),
    'monitor-tilt':src(-1,4)+base+detector(3),
    'last-layer':src(-1)+base+profile(3,1,'SF11',1)+detector(6),
    'crossing':src(-1,3)+profile(0,2,'N-BK7')+profile(1,4,'SF11')+detector(6),
    'inside':src(1)+profile(0,2,'SF11')+profile(0,5,'N-BK7')+detector(6),
    'declared':profile(0,2,'SF11')+profile(0,5,'N-BK7')+src(1).replace('SRAY 0 0','SRAY 0 2')+detector(6),
    'declared-inclined':profile(0,2,'SF11')+profile(0,5,'N-BK7')+src(1,5).replace('SRAY 0 0','SRAY 0 2')+detector(6),
    'inside-single':profile(0,5,'N-BK7')+src(1,5).replace('SRAY 0 0','SRAY 0 1')+detector(6),
    'inside-both':profile(0,5,'N-BK7')+profile(1,2,'SF11',1).replace('SPLZ 0 0','SPLZ 0 1')+src(2,5).replace('SRAY 0 0','SRAY 0 2')+detector(6),
    'inside-both-back':profile(0,5,'N-BK7')+profile(1,2,'SF11',1).replace('SPLZ 0 0','SPLZ 0 1')+src(2,178).replace('SRAY 0 0','SRAY 0 2')+detector(-1),
    'back':src(6,179)+profile(2,3,'SF11')+profile(0,5,'N-BK7')+detector(1),
    'restore':src(-1,3)+profile(0,4,'N-BK7')+profile(0,5,'SF11')+profile(.5,1,'')+detector(6),
    'coincident':src(-1)+profile(0,4,'N-BK7')+profile(0,2,'')+detector(6),
}
def fixture(key,s):
    path=folder/(key+'.zmx')
    path.write_bytes((header+s+end).replace('\r\n','\n').replace('\n','\r\n').encode('utf-16'))
    return path

def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

def capture(system,key,s):
    path=fixture(key,s)
    assert system.LoadFile(str(path),False)
    tr=system.Tools.OpenNSCRayTrace()
    try:
        tr.SplitNSCRays=False;tr.ScatterNSCRays=False;tr.UsePolarization=False;tr.IgnoreErrors=False
        tr.SaveRays=True
        tr.SaveRaysFile=path.with_suffix('.zrd').name
        tr.ZRDFormat=System.Enum.Parse(tr.ZRDFormat.GetType(),'UncompressedFullData')
        tr.ClearDetectors(0);tr.RunAndWaitForCompletion()
        result=dict(success=tr.Succeeded,dead=tr.DeadRayErrors,message=str(tr.ErrorMessage),sha=sha(path))
    finally:tr.Close()
    if result['success']:
        raw=path.with_suffix('.zrd').read_bytes()
        assert len(raw)==12+240*struct.unpack_from('<i',raw,8)[0]
        result['records']=[]
        for i in range(12,len(raw),240):
            a=struct.unpack_from('<10i25d',raw,i)
            result['records'].append(dict(object=a[2],face=a[3],inside=a[4],n=a[10],position=a[12:15],direction=a[15:18],distance=a[21],watts=a[22]))
        print(key,[(x['object'],round(x['position'][2],6),round(x['n'],6)) for x in result['records']])
    else: print(key,result)
    return result
if __name__=='__main__':
    if sys.argv[1:]==['--fixtures-only']:
        reference=json.loads((here/'native.json').read_bytes())
        assert set(cases)==set(reference)
        for key,scene in cases.items():
            assert sha(fixture(key,scene)).lower()==reference[key]['sha'].lower(), key
        print(f'{len(cases)} fixtures match the frozen OpticStudio input hashes.')
        sys.exit()
    if sys.argv[1:]:
        raise SystemExit('Usage: native.py [--fixtures-only]')
    sys.path.insert(0,str(here.parent/'boolean-scatter'))
    from common import api,System
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        results={key:capture(app.PrimarySystem,key,s) for key,s in cases.items()}
        (here/'native.json').write_text(json.dumps(results,indent=2),encoding='utf8')
    finally:
        if app:app.CloseApplication()

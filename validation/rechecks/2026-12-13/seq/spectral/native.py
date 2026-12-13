"""Isolated wavelength, equal-grid and independent plane controls. No product dependency."""
import json,sys,hashlib,math,time
import numpy as np
from pathlib import Path
from PIL import Image
here=Path(__file__).resolve().parent
root=here.parents[4]
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
ids=lambda:[p.Id for p in System.Diagnostics.Process.GetProcessesByName('OpticStudio')]
out=here/'obj'
out.mkdir(exist_ok=True)
run=sys.argv[1] if len(sys.argv)>1 else 'base'
settings=json.loads((here.parents[1]/'verification/image-comparison.json').read_text(encoding='utf-8-sig'))
native=json.loads((here.parents[2]/'2026-12-12/accuracy/edge/native-inverse.json').read_bytes())
records=[]
W,H=640,480
test=out/'xy.bmp'
im=Image.new('RGB',(W,H))
im.putdata([((x%64)*4+3, (y%64)*4+3, (x%64)*4+3) for y in range(H) for x in range(W)])
im.save(test)
photo=Path(settings[0]['settings']['SourceFile'])
def wavelengths(s,values):
    waves=s.SystemData.Wavelengths
    while waves.NumberOfWavelengths<3:waves.AddWavelength(.535,1.)
    for i,w in enumerate(values,1):
        wi=waves.GetWavelength(i)
        wi.Wavelength=w
        wi.Weight=1
    if hasattr(waves,'MakePrimary'): waves.MakePrimary(2)
    return [waves.GetWavelength(i).Wavelength for i in range(1,4)]
def shoot(s,name,field,tag,mode,pitch=0.,geometric=False,src=None):
    path=out/name;path.mkdir(exist_ok=True)
    dest=path/(tag+'.bmp')
    if src is None:src=photo if geometric else test
    an=s.Analyses.New_Analysis(api.Analysis.AnalysisIDM.ImageSimulation)
    try:
        c=api.Analysis.Settings.ExtendedScene.IAS_ImageSimulation(an.GetSettings());c.Reset()
        c.InputFile=str(src);c.OutputFile=str(dest);c.FieldHeight=field
        c.Field.SetFieldNumber(1);c.PupilSampling=api.Analysis.SampleSizes.S_32x32;c.ImageSampling=api.Analysis.SampleSizes.S_32x32
        c.PSFXPoints=3;c.PSFYPoints=3;c.UsePolarization=False;c.ApplyFixedApertures=True;c.UseRelativeIllumination=geometric
        c.Aberrations=getattr(api.Analysis.Settings.ExtendedScene.ISAberrationTypes,'Geometric' if geometric else 'None')
        c.ShowAs=api.Analysis.Settings.ExtendedScene.ISShowAsTypes.SimulatedImage;c.Reference=api.Analysis.Settings.ReferenceGia.ChiefRay
        c.GuardBand=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None');c.Oversampling=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None')
        c.PixelSize=pitch;c.XPixels=W if pitch else 0;c.YPixels=H if pitch else 0;c.SuppressFrame=False
        if mode=='rgb':c.SetWavelengthRGB()
        elif mode=='123':c.SetWavelength123()
        else:c.SetWavelengthNumber(int(mode))
        an.ApplyAndWaitForCompletion()
        result=an.GetResults();result.GetTextFile(str(dest.with_suffix('.txt')))
        with Image.open(dest) as im: b=im.convert('RGB')
        assert b.size==(W,H),b.size
        record=dict(name=name,tag=tag,field=field,pitch=pitch,geometric=geometric,mode=mode,
            actual123=c.GetWavelength123(),actualRGB=c.GetWavelengthRGB(),single=c.GetWavelengthNumber(),
            source=hashlib.sha256(src.read_bytes()).hexdigest(),width=b.width,height=b.height,
            output=hashlib.sha256(b.tobytes()).hexdigest(),inputLens=hashlib.sha256(model.read_bytes()).hexdigest(),
            waves=[s.SystemData.Wavelengths.GetWavelength(i).Wavelength for i in range(1,s.SystemData.Wavelengths.NumberOfWavelengths+1)])
        records.append(record)
        print(name,tag,record['actual123'],record['actualRGB'],record['single'],record['output'][:12],flush=True)
        (here/(run+'.json')).write_text(json.dumps(records,indent=2),encoding='utf-8')
    finally:an.Close()
    return np.asarray(b,dtype=np.int16)

def dispersive_model():
    # Independent two-lens dispersive angular train. No packaged prescription.
    data="""VERS 160527 32 1
MODE SEQ
NAME Dispersion control
UNIT MM X W X CM MR CPMM
ENPD 4
ENVD 20 1 0
GCAT SCHOTT
FTYP 0 0 2 3 0 0 1
XFLN 0 0
YFLN 0 1
FWGN 1 1
WAVM 1 .606 1
WAVM 2 .535 1
WAVM 3 .465 1
PWAV 2
"""
    for i,(r,d,m) in enumerate([(0,'INFINITY',''),(0,2,''),(-40,4,'N-SF11'),(0,110,''),(130,4,'N-SF11'),(0,10,''),(0,0,'')]):
        data+=f'SURF {i}\n'+('  STOP\n' if i==1 else '')+f'  TYPE STANDARD\n  CURV {1/r if r else 0:.17g}\n  DISZ {d}\n'
        if m:data+=f'  GLAS {m} 0 0 1.78 25 0 0 0 0 0 0\n'
        data+=f'  DIAM {2 if i==1 else 20} 1 0 0 1\n'
    return data.encode('utf-16')

def compare_address(a,b):
    # Signed monotone comparator for equal-pitch pupil positions on the two sides.
    A=(a[:,:,2]-1)//4;B=(b[:,:,2]-1)//4
    both=(A>=0)&(B>=0)
    diff=np.where(both,((B-A+32)%64)-32,0)
    return int(diff[:,W//2:].sum()-diff[:,:W//2].sum()),int(np.count_nonzero(b[:,:,2]-a[:,:,2]))

def verify(s,name,field,pitch=0):
    for geo in (False,True):
        tag='image-' if geo else 'codes-'
        automatic=shoot(s,name,field,tag+'rgb','rgb',geometric=geo)
        for b in (.465,.4653):
            wavelengths(s,[.606,.535,b])
            explicit=shoot(s,name,field,tag+str(b),'123',geometric=geo)
            delta=np.abs(explicit-automatic)
            print('NATIVE',name,tag,b,'different RGB',np.count_nonzero(delta,axis=(0,1)),
                'max RGB',delta.max(axis=(0,1)),'MAE',delta.mean(axis=(0,1)),flush=True)
    if pitch:
        fixed=shoot(s,name,field,'verify-fixed-rgb','rgb',pitch)
        explicit=shoot(s,name,field,'verify-fixed-0.4653','123',pitch)
        print('FIXED',name,'different bytes',np.count_nonzero(fixed-explicit),flush=True)
    else:
        for b in (.4652999,.4653001):
            wavelengths(s,[.606,.535,b])
            side=shoot(s,name,field,'image-'+str(b),'123',geometric=True)
            print('SIDE',name,b,np.count_nonzero(side-automatic,axis=(0,1)),flush=True)

def local_scale(s,name,field):
    fields=s.SystemData.Fields
    if fields.NumberOfFields==1:fields.AddField(0.,field,1.)
    scale=field/H/max(math.hypot(fields.GetField(i).X,fields.GetField(i).Y) for i in range(1,fields.NumberOfFields+1))
    image=s.LDE.NumberOfSurfaces-1
    results=[]
    for b in [.465,.4653]:
        wavelengths(s,[.606,.535,b])
        tool=s.Tools.OpenBatchRayTrace()
        def shot(x,y,w):
            r=tool.SingleRayNormUnpol(api.Tools.RayTrace.RaysType.Real,image,w,
                    x*scale,y*scale,0.,0.,False,0,0,*([0.]*11))
            if not r[0] or r[1] or r[2]:raise RuntimeError(str(r))
            return list(map(float,r[6:9]))
        try:
            red,green,blue=[(shot(-.5,-.5,w),shot(.5,.5,w)) for w in (1,2,3)]
            def pitch(p):
                return math.dist(p[0][:2],p[1][:2])/math.sqrt(2)
            results.append(dict(b=b,red=red,green=green,blue=blue,pitch=pitch(green),
                                inverseScale=pitch(green)/pitch(blue)))
        finally:tool.Close()
    print('MAGNIFICATION',name,[v['inverseScale'] for v in results],flush=True)
    return results

print('Before',ids(),flush=True)
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No independent license')
    print('Started',ids(),flush=True)
    app.ShowChangesInUI=False;s=app.PrimarySystem
    if run=='dispersion':
        model=out/'independent.zmx';model.write_bytes(dispersive_model())
        if not s.LoadFile(str(model),False):raise RuntimeError('Dispersive layout')
        reference=shoot(s,'train',.25,'rgb','rgb')
        assert np.count_nonzero(reference[:,:,2])>W*H*.6
        # Independent null test: report identical native bitmaps, never fit the product or either sample.
        def compare(b):
            wavelengths(s,[.606,.535,b])
            image=shoot(s,'train',.25,'probe-'+format(b,'.12f'),'123')
            delta,count=compare_address(reference,image)
            print(f'control {b:.12f}: {delta} signed addresses, {count} different blue bytes',flush=True)
            return delta
        low,high=.464,.466
        v,u=compare(low),compare(high)
        if v*u>=0:raise ValueError('Expected an independent, dispersive wavelength bracket.')
        for i in range(18):
            mid=(low+high)/2
            d=compare(mid)
            if d==0:break
            if v*d>0:low=mid
            else:high=mid
        print('interval',low,mid,high,flush=True)
        sys.exit(0)
    if run=='holdout':
        scales={}
        model=out/'independent.zmx';model.write_bytes(dispersive_model())
        if not s.LoadFile(str(model),False):raise RuntimeError('Dispersive layout')
        verify(s,'train',.25)
    for entry in settings:
        name=entry['Name']
        source=root/'src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal'/(name+'.ZMX')
        model=out/source.name
        model.write_bytes(source.read_bytes())
        if not s.LoadFile(str(model),False):raise RuntimeError(name)
        s.MCE.SetCurrentConfiguration(1)
        field=float(entry['settings']['FieldHeight'])
        pitch=next(r['pitch'] for r in native if r['name']==name)
        if run=='base':
            shoot(s,name,field,'rgb','rgb')
            shoot(s,name,field,'rgb-fixed','rgb',pitch)
            shoot(s,name,field,'rgb-photo','rgb',geometric=True)
            wavelengths(s,[.606,.535,.465])
            shoot(s,name,field,'explicit','123')
            shoot(s,name,field,'explicit-fixed','123',pitch)
            shoot(s,name,field,'explicit-photo','123',geometric=True)
            shoot(s,name,field,'blue-only','3',pitch)
            for b in [.464,.4649,.46499,.46501,.4651,.466]:
                wavelengths(s,[.606,.535,b])
                shoot(s,name,field,f'blue-{b:g}','123',pitch)
        if run=='holdout':
            verify(s,name,field,pitch)
            scales[name]=local_scale(s,name,field)
            (here/'chief.json').write_text(json.dumps(scales,indent=2),encoding='utf-8')
        assert source.read_bytes()==model.read_bytes()
finally:
    if app is not None:app.CloseApplication()
    time.sleep(3); print('After CloseApplication',ids(),flush=True)

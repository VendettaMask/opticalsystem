"""Independent plane magnification and afocal image-plane projection controls."""
import sys,math,json,hashlib
from pathlib import Path
from PIL import Image
here=Path(__file__).resolve().parent
repo=here.parents[3]
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
group=sys.argv[1]
root=here/'bin'/group
root.mkdir(exist_ok=True,parents=True)
def lens(f):
    data='''VERS 160527 32 1
MODE SEQ
NAME Independent afocal detector
UNIT MM X W X CM MR CPMM
ENPD 1
ENVD 20 1 0
FTYP 0 0 2 1 0 0 1
XFLN 0 0
YFLN 0 30
FWGN 1 1
WAVM 1 .55 1
PWAV 1
SURF 0
  TYPE STANDARD
  CURV 0
  DISZ INFINITY
  DIAM 1 0 0 0 1
SURF 1
  STOP
  TYPE STANDARD
  CURV 0
  DISZ 0
  DIAM 0.5 1 0 0 1
'''
    if f:
        data+=f'''SURF 2
  TYPE PARAXIAL
  CURV 0
  PARM 1 {f}
  PARM 2 1
  DISZ 0
  DIAM 1 1 0 0 1
'''
    data+=f'''SURF {3 if f else 2}
  TYPE STANDARD
  CURV 0
  DISZ 0
  DIAM 10 1 0 0 1
'''
    path=root/f'model{f}.zmx'
    path.write_text(data,encoding='utf16')
    return path
def shots(s,w,h,f,height,sample,pix,size,kind,tag):
    path=root/f'input{w}-{h}.bmp'
    if not path.exists():
        im=Image.new('RGB',(w,h))
        im.putdata([(4*x%256+3,4*y%256+3,255) for y in range(h) for x in range(w)])
        im.save(path)
    analysis=s.Analyses.New_Analysis(api.Analysis.AnalysisIDM.ImageSimulation)
    dest=root/f'case{len(records):03}.bmp'
    try:
        c=api.Analysis.Settings.ExtendedScene.IAS_ImageSimulation(analysis.GetSettings()); c.Reset()
        c.InputFile=str(path);c.OutputFile=str(dest);c.FieldHeight=height
        c.Field.SetFieldNumber(1);c.SetWavelengthRGB()
        c.PupilSampling=getattr(api.Analysis.SampleSizes,f'S_{sample}x{sample}');c.ImageSampling=getattr(api.Analysis.SampleSizes,f'S_{size}x{size}')
        c.PSFXPoints=3;c.PSFYPoints=3;c.UsePolarization=False;c.ApplyFixedApertures=True;c.UseRelativeIllumination=True
        c.Aberrations=getattr(api.Analysis.Settings.ExtendedScene.ISAberrationTypes,'Geometric' if kind!='plain' else 'None')
        c.ShowAs=api.Analysis.Settings.ExtendedScene.ISShowAsTypes.PSFGrid if kind=='psf' else api.Analysis.Settings.ExtendedScene.ISShowAsTypes.SimulatedImage
        c.Reference=api.Analysis.Settings.ReferenceGia.ChiefRay
        c.GuardBand=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None');c.Oversampling=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None')
        c.PixelSize=pix;c.XPixels=w if pix else 0;c.YPixels=h if pix else 0;c.SuppressFrame=False
        analysis.ApplyAndWaitForCompletion()
        result=analysis.GetResults()
        result.GetTextFile(str(dest.with_suffix('.txt')))
        with Image.open(dest) as f0:im=f0.convert('RGB')
        assert im.size==(w,h)
        im.save(dest.with_suffix('.png'))
        records.append(dict(w=w,h=h,f=f,field=height,pitch=pix,kind=kind,psf=size,sampling=sample,scale=tag,file=dest.stem,
                 sha=hashlib.sha256(im.tobytes()).hexdigest()))
        (here/(group+'.json')).write_text(json.dumps(records,indent=2)+'\n')
        print(len(records),kind,w,h,f,height,pix,flush=True)
    finally:analysis.Close()
records=[]
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if not app or not app.IsValidLicenseForAPI:raise RuntimeError('Need a separate license')
    app.ShowChangesInUI=False
    s=app.PrimarySystem
    if group in ['native-optic','held-optic']:
        settings=[(100,16),(70,20),(120,12)] if group=='native-optic' else [(91,14),(79,18),(133,10),(53,23)]
        for f,field in settings:
            if not s.LoadFile(str(lens(f)),False):raise RuntimeError('Cannot load')
            for n in [32,64,128]:
                shots(s,640,480,f,field,n,0.,32,'psf',1)
    else:
        pairs=[(640,480,32),(768,512,64),(512,512,32)] if group=='compact' else [(422,338,32),(624,412,64),(744,560,128),(840,630,32)]
        shifts=(2.14,3.58,5.38,6.18) if group=='compact' else (1.72,3.21,4.27,6.91)
        if not s.LoadFile(str(lens(0)),False):raise RuntimeError('Cannot load')
        for w,h,n in pairs:
            for shift in shifts:
                field=.01
                q=1-2*shift/(w-1)
                pitch=2*math.sin(math.radians(.5*field/h))*q
                for kind in ('plain','geo'):
                    shots(s,w,h,0,field,32,pitch,n,kind,q)
finally:
    if app:app.CloseApplication()
    print('CLOSED')

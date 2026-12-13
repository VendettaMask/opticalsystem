"""Measure exported sample locations with incidence encoded independently along each axis."""
from pathlib import Path
import sys, math, json, tempfile, shutil, hashlib
import numpy as np
from PIL import Image
here=Path(__file__).resolve().parent
repo=here.parents[3]
out=here/'probes'
out.mkdir(exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
app=api.ZOSAPI_Connection().CreateNewApplication()
records=[]
try:
    if not app or not app.IsValidLicenseForAPI: raise RuntimeError('No standalone session')
    app.ShowChangesInUI=False
    s=app.PrimarySystem
    with tempfile.TemporaryDirectory() as tmp:
        for lens,height in [('plane-afocal',1.),('Binocular_System',2.1213203),('Beam Expander',.1)]:
            origin=here.parent/'accuracy/lattice/plane-afocal.zmx' if lens.startswith('plane') else repo/'src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal'/(lens+'.ZMX')
            p=Path(tmp)/origin.name
            shutil.copyfile(origin,p)
            if not s.LoadFile(str(p),False):raise RuntimeError('Load failed')
            plane=lens.startswith('plane')
            for nx,ny,dx,dy,psf,scale in [(640,480,640,480,3,1.),(640,480,640,480,7,1.),(640,480,704,544,3,1.),
                                        (640,480,672,480,3,1.),(640,480,640,512,3,1.),(640,480,608,448,3,1.),
                                        (320,240,320,240,3,1.),(800,600,800,600,3,1.),(512,512,512,512,3,1.),
                                        (640,480,640,480,3,1.003),(640,480,640,480,3,1.012),(640,480,640,480,3,.994),
                                        (640,480,640,480,3,.98)]:
                pitch=2*math.sin(math.radians(height*.5/ny))*scale if plane else (0. if scale==1 else (.0006170083819857626 if lens.startswith('Binocular') else .0000012262726782259223)*480/ny*scale)
                for axis in ['xy'] if plane else ['x','y']:
                    ys,xs=np.indices((ny,nx))
                    tag=f'{lens}-{nx}-{ny}-{dx}-{dy}-{psf}-{scale}-{axis}'
                    source=Path(tmp)/('in'+axis+'.bmp')
                    code=np.stack([xs,ys,np.full_like(xs,63)],axis=2) if plane else np.repeat((xs if axis=='x' else ys)[:,:,None],3,axis=2)
                    Image.fromarray((4*(code%64)+3).astype('uint8')).save(source)
                    path=Path(tmp)/(tag+'.bmp')
                    a=s.Analyses.New_Analysis(api.Analysis.AnalysisIDM.ImageSimulation)
                    try:
                        c=api.Analysis.Settings.ExtendedScene.IAS_ImageSimulation(a.GetSettings());c.Reset()
                        c.InputFile=str(source);c.OutputFile=str(path);c.FieldHeight=height
                        c.Field.SetFieldNumber(1);c.PupilSampling=api.Analysis.SampleSizes.S_32x32;c.ImageSampling=api.Analysis.SampleSizes.S_32x32
                        c.PSFXPoints=psf;c.PSFYPoints=psf;c.UsePolarization=False;c.ApplyFixedApertures=True;c.UseRelativeIllumination=False
                        c.Aberrations=getattr(api.Analysis.Settings.ExtendedScene.ISAberrationTypes,'None')
                        c.ShowAs=api.Analysis.Settings.ExtendedScene.ISShowAsTypes.SimulatedImage;c.Reference=api.Analysis.Settings.ReferenceGia.ChiefRay
                        c.GuardBand=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None');c.Oversampling=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None')
                        c.PixelSize=pitch;c.XPixels=dx;c.YPixels=dy;c.SuppressFrame=False
                        a.ApplyAndWaitForCompletion()
                        bitmap=Image.open(path).convert('RGB')
                        if bitmap.size!=(dx,dy):
                            print('Auto size',tag,bitmap.size,flush=True)
                        bitmap.save(out/(tag+'.png'))
                        records.append(dict(tag=tag,actual=bitmap.size,pitch=pitch,source=hashlib.sha256(source.read_bytes()).hexdigest(),optic=hashlib.sha256(origin.read_bytes()).hexdigest(),data=hashlib.sha256(bitmap.tobytes()).hexdigest()))
                        (out/'manifest.json').write_text(json.dumps(records,indent=2))
                        print(tag,flush=True)
                    finally:a.Close()
finally:
    if app:app.CloseApplication()

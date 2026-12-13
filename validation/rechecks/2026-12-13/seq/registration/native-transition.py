"""Independent afocal plane: physical lattice boundaries, not a sample-specific crop."""
import json,sys,math
from pathlib import Path
from PIL import Image
here=Path(__file__).resolve().parent;repo=here.parents[4];out=here/'bin'/sys.argv[1];out.mkdir(parents=True,exist_ok=True)
text='VERS 160527 32 1\nMODE SEQ\nNAME Independent angular lattice\nUNIT MM X W X CM MR CPMM\nENPD 10\nENVD 20 1 0\nGFAC 0 0\nFTYP 0 0 2 1 0 0 1\nXFLN 0 0\nYFLN 0 1\nFWGN 1 1\nWAVM 1 .55 1\nPWAV 1\n'
for i in range(3):
    text+=f'SURF {i}\n  TYPE STANDARD\n  CURV 0\n  DISZ '+('INFINITY' if i==0 else '10' if i==1 else '0')+'\n  DIAM 5 0 0 0 1\n'
    if i==1:text+='  STOP\n'
file=out/'plane-afocal.zmx';file.write_text(text,encoding='utf-16')
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY);app=api.ZOSAPI_Connection().CreateNewApplication();records=[]
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No independent native license')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    if not s.LoadFile(str(file.resolve()),False):raise RuntimeError('Plane load failed')
    for w,h,size,fields in [(w,240,32,3) for w in (160,180,192,208,216,224,240,256,280,320,384,448,512,576,640,768,1024,1280)]:
        source=out/f'{w}-lattice.bmp'
        im=Image.new('RGB',(w,h))
        im.putdata([(4*x%256+3,4*y%256+3,255) for y in range(h) for x in range(w)])
        im.save(source)
        for nPass in range(20):
            # Locate the two transitions of the last complete footprint by bisection.
            if nPass in (0,10):
                m=2.5/w
                # Use a measured active phase to bracket both sides, including
                # the short-width controls. A bracket miss is rejected by characterize.py.
                middle=1+4*m+.018
                left,right=(1.,middle) if nPass==0 else (middle,1+5*m+.09)
            delta=(left+right)/2
            scale=1+delta/((w-1)/2)
            field=.05
            pitch=2*math.sin(math.radians(.5*field/h))*scale;tag='projection'
            analysis=s.Analyses.New_Analysis(api.Analysis.AnalysisIDM.ImageSimulation)
            try:
                c=api.Analysis.Settings.ExtendedScene.IAS_ImageSimulation(analysis.GetSettings());c.Reset()
                c.InputFile=str(source.resolve());c.OutputFile=str((out/(tag+'.bmp')).resolve());c.FieldHeight=field
                c.Field.SetFieldNumber(1);c.PupilSampling=api.Analysis.SampleSizes.S_32x32;c.ImageSampling=getattr(api.Analysis.SampleSizes, f'S_{size}x{size}')
                c.PSFXPoints=fields;c.PSFYPoints=fields;c.UsePolarization=False;c.ApplyFixedApertures=True;c.UseRelativeIllumination=False
                c.Aberrations=getattr(api.Analysis.Settings.ExtendedScene.ISAberrationTypes,'None')
                c.ShowAs=api.Analysis.Settings.ExtendedScene.ISShowAsTypes.SimulatedImage;c.Reference=api.Analysis.Settings.ReferenceGia.ChiefRay
                c.GuardBand=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None');c.Oversampling=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None')
                c.PixelSize=pitch;c.XPixels=w;c.YPixels=h;c.SuppressFrame=False
                analysis.ApplyAndWaitForCompletion()
                result=analysis.GetResults()
                result.GetTextFile(str(out/(tag+'.txt')))
                with Image.open(out/(tag+'.bmp')) as f:
                    bitmap=f.convert('RGB')
                assert bitmap.size==(w,h)
                dark=bitmap.getpixel((w-2,h//3))[0]==0
                if dark==(nPass<10):right=delta
                else:left=delta
                bitmap.save(out/f'case{len(records):03}.png')
                row=[[bitmap.getpixel((x,y))[0] for x in range(w)] for y in (h//3,h//2)]
                col=[[bitmap.getpixel((x,y))[1] for y in range(h)] for x in (w//3,w//2)]
                records.append(dict(w=w,h=h,size=size,fields=fields,delta=delta,scale=scale,row=row,col=col))
                with (out/'data.jsonl').open('w' if len(records)==1 else 'a',encoding='utf8') as f:
                    f.write(json.dumps(records[-1])+'\n')
                if len(records)%10==0:print('DONE',len(records),w,delta,flush=True)
            finally:analysis.Close()
finally:
    if app is not None:app.CloseApplication()

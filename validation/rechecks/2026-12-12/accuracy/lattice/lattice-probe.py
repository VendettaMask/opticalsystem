"""Independent afocal plane: physical lattice boundaries, not a sample-specific crop."""
import json,sys,math
from pathlib import Path
from PIL import Image
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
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
    for pattern in ('lattice',):
        source=out/(pattern+'.bmp');im=Image.new('RGB',(640,480),(128,128,128))
        if pattern=='lattice':
            for y in range(480):
                for x in range(640):im.putpixel((x,y),(4*x%256+3,4*y%256+3,255))
        im.save(source)
        for scale in (.97,.985,.990,.996,.999,1.,1.00001,1.0001,1.0005,1.001,1.002,1.003,1.004,1.005,1.01,1.016,1.01725,1.018,1.02,1.03,1.04,1.05,1.08,1.12):
            pitch=2*math.sin(math.radians(.5/480))*scale;tag=pattern+'-'+str(scale)
            analysis=s.Analyses.New_Analysis(api.Analysis.AnalysisIDM.ImageSimulation)
            try:
                c=api.Analysis.Settings.ExtendedScene.IAS_ImageSimulation(analysis.GetSettings());c.Reset()
                c.InputFile=str(source.resolve());c.OutputFile=str((out/(tag+'.bmp')).resolve());c.FieldHeight=1
                c.Field.SetFieldNumber(1);c.PupilSampling=api.Analysis.SampleSizes.S_32x32;c.ImageSampling=api.Analysis.SampleSizes.S_32x32
                c.PSFXPoints=3;c.PSFYPoints=3;c.UsePolarization=False;c.ApplyFixedApertures=True;c.UseRelativeIllumination=False
                c.Aberrations=getattr(api.Analysis.Settings.ExtendedScene.ISAberrationTypes,'None')
                c.ShowAs=api.Analysis.Settings.ExtendedScene.ISShowAsTypes.SimulatedImage;c.Reference=api.Analysis.Settings.ReferenceGia.ChiefRay
                c.GuardBand=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None');c.Oversampling=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None')
                c.PixelSize=pitch;c.XPixels=640;c.YPixels=480;c.SuppressFrame=False
                analysis.ApplyAndWaitForCompletion();result=analysis.GetResults();result.GetTextFile(str(out/(tag+'.txt')))
                bitmap=Image.open(out/(tag+'.bmp')).convert('RGB');bitmap.save(out/(tag+'.png'))
                records.append(dict(pattern=pattern,scale=scale,pitch=pitch,width=bitmap.width,height=bitmap.height,
                    centerRow=[bitmap.getpixel((x,240)) for x in range(640)],centerColumn=[bitmap.getpixel((320,y)) for y in range(480)]))
                (out/'native-raster.json').write_text(json.dumps(records,indent=2),encoding='utf8');print('DONE '+tag,flush=True)
            finally:analysis.Close()
finally:
    if app is not None:app.CloseApplication()

"""Independent full-frame controls; retain original raster and complete settings."""
import hashlib
import json
from pathlib import Path
import shutil
import sys
import tempfile
import time
repo=Path(sys.argv[1]);output=Path(sys.argv[2]).resolve();output.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
from System import Enum
from PIL import Image
app=api.ZOSAPI_Connection().CreateNewApplication()
if app is None:raise RuntimeError('Independent server unavailable')
def enum(t,name):return Enum.Parse(t,name)
try:
    if not app.IsValidLicenseForAPI:raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False
    sources=repo/'src/OpticalSystemDesign.App/Assets/SequentialExamples'
    photo=sources/'Images/Demo picture -  640 x 480.bmp'
    records=[]
    with tempfile.TemporaryDirectory(prefix='image-boundary-') as scratch:
        for stem,height,pitch in (('Binocular_System',2.1213203,.0006170083819857626),('Beam Expander',.1,.0000012262726782259223)):
            original=next(p for p in sources.rglob('*') if p.suffix.lower()=='.zmx' and p.stem==stem)
            folder=output/stem;folder.mkdir(exist_ok=True)
            for sampling in (32,):
                label='source-x'+str(sampling//32);guard=False;explicit=False
                copied=Path(scratch)/original.name;shutil.copyfile(original,copied)
                system=app.PrimarySystem
                if not system.LoadFile(str(copied),False):raise RuntimeError('Native lens load failed')
                waves=[system.SystemData.Wavelengths.GetWavelength(i).Wavelength for i in range(1,system.SystemData.Wavelengths.NumberOfWavelengths+1)]
                analysis=system.Analyses.New_Analysis(api.Analysis.AnalysisIDM.ImageSimulation)
                try:
                    settings=api.Analysis.Settings.ExtendedScene.IAS_ImageSimulation(analysis.GetSettings());settings.Reset()
                    settings.InputFile=str(photo);settings.OutputFile=str(folder/(label+'.bmp'));settings.FieldHeight=height
                    settings.FlipSource=getattr(api.Analysis.Settings.ExtendedScene.ISFlipTypes,'None')
                    settings.RotationSource=api.Analysis.Settings.Rotations.Rotate_0
                    settings.Oversampling=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None' if sampling==32 else 'X'+str(sampling//32))
                    settings.GuardBand=api.Analysis.Settings.ExtendedScene.ISSamplings.X2 if guard else getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None')
                    settings.Field.SetFieldNumber(1);settings.PupilSampling=api.Analysis.SampleSizes.S_32x32
                    settings.ImageSampling=getattr(api.Analysis.SampleSizes,'S_'+str(sampling)+'x'+str(sampling));settings.PSFXPoints=3;settings.PSFYPoints=3
                    settings.UsePolarization=False;settings.ApplyFixedApertures=True;settings.UseRelativeIllumination=True
                    settings.Aberrations=api.Analysis.Settings.ExtendedScene.ISAberrationTypes.Geometric
                    settings.ShowAs=api.Analysis.Settings.ExtendedScene.ISShowAsTypes.SimulatedImage
                    settings.Reference=api.Analysis.Settings.ReferenceGia.ChiefRay
                    settings.FlipImage=getattr(api.Analysis.Settings.ExtendedScene.ISFlipTypes,'None')
                    settings.PixelSize=pitch if explicit else 0.;settings.XPixels=640 if explicit else 0;settings.YPixels=480 if explicit else 0
                    settings.SuppressFrame=False
                    start=time.perf_counter();analysis.ApplyAndWaitForCompletion();data=analysis.GetResults()
                    data.GetTextFile(str(folder/(label+'.txt')))
                    bitmap=folder/(label+'.bmp')
                    if not bitmap.exists():raise RuntimeError('Native analysis produced no complete bitmap')
                    image=Image.open(bitmap);image.save(folder/(label+'.png'))
                    grids=[]
                    for i in range(data.NumberOfDataGridsRgb):
                        grid=data.GetDataGridRgb(i);grids.append(dict(nx=grid.Nx,ny=grid.Ny,description=str(grid.Description)))
                    records.append(dict(file=stem,variant=label,seconds=time.perf_counter()-start,shape=image.size,waves=waves,
                        originalSha256=hashlib.sha256(original.read_bytes()).hexdigest(),inputSha256=hashlib.sha256(photo.read_bytes()).hexdigest(),
                        pupilSampling=str(settings.PupilSampling),psfSampling=str(settings.ImageSampling),
                        guard=str(settings.GuardBand),oversampling=str(settings.Oversampling),pixelSize=settings.PixelSize,xPixels=settings.XPixels,yPixels=settings.YPixels,rgbGrids=grids))
                    (output/'native-image-controls.json').write_text(json.dumps(records,indent=2),encoding='utf8')
                    print('DONE '+stem+' '+label,flush=True)
                finally:analysis.Close()
finally:app.CloseApplication()




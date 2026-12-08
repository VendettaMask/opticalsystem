"""Independent full-resolution coded-source controls; no edits to optical prescriptions."""
import hashlib
import json
from pathlib import Path
import shutil
import sys
import tempfile
import time

from PIL import Image

repo = Path(sys.argv[1])
output = Path(sys.argv[2])
output.mkdir(parents=True, exist_ok=True)
sys.path.insert(0, str(repo / 'tools/zemax_parity'))
from zosapi_export import load_zosapi, DEFAULT_ZEMAX_DIRECTORY

api = load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
sources = repo / 'src/OpticalSystemDesign.App/Assets/SequentialExamples'
patterns = {}
for name in ('x-low', 'x-high', 'white'):
    image = Image.new('RGB', (640, 480))
    for y in range(480):
        for x in range(640):
            value = (x % 256 if name == 'x-low' else
                     255 if name == 'white' or y == 240 else (x // 256 + 1) * 64)
            image.putpixel((x, y), (value,) * 3)
    path = output / (name + '.bmp')
    image.save(path)
    patterns[name] = path

app = api.ZOSAPI_Connection().CreateNewApplication()
records = []
try:
    if app is None or not app.IsValidLicenseForAPI:
        raise RuntimeError('Independent native session unavailable')
    app.ShowChangesInUI = False
    with tempfile.TemporaryDirectory(prefix='coded-mapping-') as scratch:
        for stem, height in (('Binocular_System', 2.1213203), ('Beam Expander', .1)):
            original = next(p for p in sources.rglob('*') if p.suffix.lower() == '.zmx' and p.stem == stem)
            copied = Path(scratch) / original.name
            shutil.copyfile(original, copied)
            system = app.PrimarySystem
            if not system.LoadFile(str(copied), False):
                raise RuntimeError('Independent native lens load failed')
            folder = output / stem
            folder.mkdir(exist_ok=True)
            for pattern, mode in (('x-low', 'None'), ('x-high', 'None'), ('white', 'None'), ('white', 'Geometric')):
                label = pattern + '-' + mode
                analysis = system.Analyses.New_Analysis(api.Analysis.AnalysisIDM.ImageSimulation)
                try:
                    c = api.Analysis.Settings.ExtendedScene.IAS_ImageSimulation(analysis.GetSettings())
                    c.Reset()
                    c.InputFile = str(patterns[pattern].resolve())
                    c.OutputFile = str((folder / (label + '.bmp')).resolve())
                    c.FieldHeight = height
                    c.Field.SetFieldNumber(1)
                    c.PupilSampling = api.Analysis.SampleSizes.S_32x32
                    c.ImageSampling = api.Analysis.SampleSizes.S_32x32
                    c.PSFXPoints = 3
                    c.PSFYPoints = 3
                    c.UsePolarization = False
                    c.ApplyFixedApertures = True
                    c.UseRelativeIllumination = False
                    c.Aberrations = getattr(api.Analysis.Settings.ExtendedScene.ISAberrationTypes, mode)
                    c.ShowAs = api.Analysis.Settings.ExtendedScene.ISShowAsTypes.SimulatedImage
                    c.Reference = api.Analysis.Settings.ReferenceGia.ChiefRay
                    c.GuardBand = getattr(api.Analysis.Settings.ExtendedScene.ISSamplings, 'None')
                    c.Oversampling = getattr(api.Analysis.Settings.ExtendedScene.ISSamplings, 'None')
                    c.PixelSize = 0.
                    c.XPixels = 0
                    c.YPixels = 0
                    c.SuppressFrame = False
                    start = time.perf_counter()
                    analysis.ApplyAndWaitForCompletion()
                    result = analysis.GetResults()
                    result.GetTextFile(str(folder / (label + '.txt')))
                    image = Image.open(folder / (label + '.bmp')).convert('RGB')
                    if image.size != (640, 480):
                        raise RuntimeError('Full original raster required')
                    image.save(folder / (label + '.png'))
                    grids = []
                    for index in range(result.NumberOfDataGridsRgb):
                        grid = result.GetDataGridRgb(index)
                        pixels = []
                        for x, y in ((0, 0), (320, 240), (638, 245), (639, 206), (638, 206), (639, 245)):
                            if x < grid.Nx and y < grid.Ny:
                                raw = grid.GetValue(y, x)
                                reverse = grid.GetValue(grid.Ny-1-y, x)
                                pixels.append(dict(x=x, y=y, rgb=[raw.R,raw.G,raw.B], reverseY=[reverse.R,reverse.G,reverse.B], bitmap=image.getpixel((x,y))))
                        grids.append(dict(index=index,nx=grid.Nx,ny=grid.Ny,description=str(grid.Description),pixels=pixels))
                    records.append(dict(file=stem, pattern=pattern, mode=mode, seconds=time.perf_counter()-start,
                                        shape=image.size, sourceSha256=hashlib.sha256(patterns[pattern].read_bytes()).hexdigest(),
                                        originalSha256=hashlib.sha256(original.read_bytes()).hexdigest(),
                                        pupil=str(c.PupilSampling), psf=str(c.ImageSampling), illumination=c.UseRelativeIllumination, grids=grids))
                    (output / 'native-mapping-controls.json').write_text(json.dumps(records, indent=2), encoding='utf8')
                    print('DONE', stem, label, flush=True)
                finally:
                    analysis.Close()
finally:
    if app is not None:
        app.CloseApplication()

"""Read the independent plane result separately from its exported BMP."""
import json, sys
from pathlib import Path
repo=Path(sys.argv[1]); out=Path(sys.argv[2]); out.mkdir(parents=True, exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY); app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if app is None or not app.IsValidLicenseForAPI: raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI=False; s=app.PrimarySystem
    source=out.parent/'native-raster'
    if not s.LoadFile(str(source/'plane-afocal.zmx'),False): raise RuntimeError('Plane load failed')
    a=s.Analyses.New_Analysis(api.Analysis.AnalysisIDM.ImageSimulation)
    try:
        c=api.Analysis.Settings.ExtendedScene.IAS_ImageSimulation(a.GetSettings()); c.Reset()
        c.InputFile=str(source/'edge-coded.bmp'); c.OutputFile=str(out/'plane-export.bmp'); c.FieldHeight=1
        c.Field.SetFieldNumber(1); c.PupilSampling=api.Analysis.SampleSizes.S_32x32; c.ImageSampling=api.Analysis.SampleSizes.S_32x32
        c.PSFXPoints=3; c.PSFYPoints=3; c.UsePolarization=False; c.ApplyFixedApertures=True; c.UseRelativeIllumination=False
        c.Aberrations=api.Analysis.Settings.ExtendedScene.ISAberrationTypes.Geometric
        c.ShowAs=api.Analysis.Settings.ExtendedScene.ISShowAsTypes.SimulatedImage
        c.Reference=api.Analysis.Settings.ReferenceGia.ChiefRay
        c.GuardBand=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None')
        c.Oversampling=getattr(api.Analysis.Settings.ExtendedScene.ISSamplings,'None')
        c.PixelSize=3.6361026077070837e-05; c.XPixels=640; c.YPixels=480; c.SuppressFrame=False
        a.ApplyAndWaitForCompletion(); r=a.GetResults()
        result={'dataGrids':int(r.NumberOfDataGrids),'dataGridsRgb':int(r.NumberOfDataGridsRgb),
            'dataSeries':int(r.NumberOfDataSeries),'dataSeriesRgb':int(r.NumberOfDataSeriesRgb),'grids':[]}
        for i in range(r.NumberOfDataGridsRgb):
            g=r.GetDataGridRgb(i); entry={'nx':int(g.Nx),'ny':int(g.Ny),'description':str(g.Description),
                'members':[str(v.Name) for v in g.GetType().GetMembers()],'pixels':[]}
            for x,y in ((0,240),(1,240),(637,240),(638,240),(639,240),(639,0),(320,479)):
                v=g.GetValue(y,x)
                entry['pixels'].append({'x':x,'y':y,'value':str(v),'members':[str(p.Name) for p in v.GetType().GetProperties()],
                    'fields':{str(p.Name):str(p.GetValue(v)) for p in v.GetType().GetProperties()}})
            result['grids'].append(entry)
        (out/'native-result-rgb.json').write_text(json.dumps(result,indent=2),encoding='utf8')
        print(json.dumps(result),flush=True)
    finally: a.Close()
finally:
    if app is not None: app.CloseApplication()

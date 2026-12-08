"""Independent diagnostic of an active native zero Jones source; no acceptance override."""
import json, sys, math
from pathlib import Path
repo, out = map(Path, sys.argv[1:3]); out.mkdir(parents=True, exist_ok=True)
sys.path.insert(0, str(repo / 'tools/zemax_parity'))
from zosapi_export import load_zosapi, DEFAULT_ZEMAX_DIRECTORY
api = load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
app = api.ZOSAPI_Connection().CreateNewApplication(); records = []
try:
    if app is None or not app.IsValidLicenseForAPI: raise RuntimeError('Independent license unavailable')
    app.ShowChangesInUI = False; s = app.PrimarySystem
    cases = ((True,False,0.,0.,0.,0.), (True,False,1.,0.,0.,0.), (False,False,0.,0.,0.,0.), (True,True,0.,0.,0.,0.))
    if '--oblique' in sys.argv:
        cases = tuple((True,False,0.,jy,angle,phase) for angle,phase in ((0.,45.),(20.,73.),(60.,-23.)) for jy in (0.,1.))
    for polarized, random, jx, jy, angle, phase in cases:
        s.New(False); s.MakeNonSequential()
        source = s.NCE.GetObjectAt(1); source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
        t = math.radians(angle); phi = math.radians(37.)
        for i, value in enumerate((1,1,1,1,0,math.sin(t)*math.cos(phi),math.sin(t)*math.sin(phi),math.cos(t),0), 1):
            c = source.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn, 'Par'+str(i)))
            if str(c.DataType) == 'Integer': c.IntegerValue = int(value)
            else: c.DoubleValue = float(value)
        source.SourcesData.RandomPolarization = random; source.SourcesData.Jx = jx; source.SourcesData.Jy = jy
        source.SourcesData.YPhase = phase
        s.NCE.InsertNewObjectAt(2); detector = s.NCE.GetObjectAt(2)
        detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorRectangle)); detector.ZPosition = 5
        for i, value in ((1,20.), (2,20.), (3,2), (4,2)):
            c = detector.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn, 'Par'+str(i)))
            if str(c.DataType) == 'Integer': c.IntegerValue = int(value)
            else: c.DoubleValue = float(value)
        trace = s.Tools.OpenNSCRayTrace()
        tag = 'control-'+str(len(records)+1)
        s.SaveAs(str(out / (tag+'.zmx')))
        try:
            trace.UsePolarization = polarized; trace.SplitNSCRays = False; trace.ScatterNSCRays = False; trace.IgnoreErrors = False
            trace.SaveRays = True; trace.SaveRaysFile = tag+'.zrd'; trace.ZRDFormat = System.Enum.Parse(trace.ZRDFormat.GetType(), 'UncompressedFullData')
            trace.ClearDetectors(0); trace.RunAndWaitForCompletion()
            status = dict(succeeded=trace.Succeeded, errors=trace.DeadRayErrors, message=str(trace.ErrorMessage), polarized=trace.UsePolarization)
        finally: trace.Close()
        ok, power = s.NCE.GetDetectorData(2, 0, 0, 0.)
        reader = s.Tools.OpenRayDatabaseReader()
        try:
            reader.ZRDFile = str(out / (tag+'.zrd')); reader.RunAndWaitForCompletion(); result = reader.GetResults(); rays=[]
            def read(name):
                m = next(m for m in result.GetType().GetMethods() if m.Name == name); ps = m.GetParameters()
                vs = getattr(result, name)(*[System.Activator.CreateInstance(p.ParameterType.GetElementType()) for p in ps])
                return bool(vs[0]), {p.Name:(str(v) if v is not None and p.ParameterType.GetElementType().IsEnum else v) for p,v in zip(ps,vs[1:])}
            while True:
                valid, ray = read('ReadNextResult')
                if not valid: break
                parts=[]
                while True:
                    valid, part = read('ReadNextSegmentFull')
                    if not valid: break
                    parts.append(part)
                rays.append(dict(ray=ray,segments=parts))
        finally: reader.Close()
        row = dict(requested=dict(polarized=polarized,random=random,jx=jx,jy=jy,angle=angle,phase=phase),
                   actual=dict(random=source.SourcesData.RandomPolarization,jx=source.SourcesData.Jx,jy=source.SourcesData.Jy),
                   status=status, power=power if ok else None, rays=rays)
        records.append(row); s.SaveAs(str(out / ('control-'+str(len(records))+'.zmx')))
        (out / 'native-zero-jones.json').write_text(json.dumps(records, indent=2), encoding='utf8'); print(dict(tag=tag,status=status,power=power), flush=True)
finally:
    if app is not None: app.CloseApplication()

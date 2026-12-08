"""Trace newly executable original files at their saved ray counts in an independent server."""
import hashlib
import json
from pathlib import Path
import shutil
import sys
import tempfile
import time
repo=Path(sys.argv[1]);output=Path(sys.argv[2]);sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
app=api.ZOSAPI_Connection().CreateNewApplication()
if app is None:raise RuntimeError('Independent native server unavailable')
try:
    if not app.IsValidLicenseForAPI:raise RuntimeError('Native API license unavailable')
    app.ShowChangesInUI=False
    sources=['Coherence Interference and Diffraction/Interference Example 2- A Mach-Zehnder Interferometer.ZMX','Scattering/Mixed Lambertian Gaussian Specular Scattering.ZMX', "Geometry Creation/Ring Array Example 1- Fly's Eye Array.ZMX",'Geometry Creation/Ring Array Example 2- Spiral of Archimedes.ZMX','Geometry Creation/Ring Array Example 3- Hexapolar Array.ZMX']
    for relative in sources:
        if '--rings-only' in sys.argv and not relative.startswith('Geometry Creation/'):continue
        if '--lighting-only' in sys.argv and not relative.startswith('LightningTrace/'):continue
        if '--blackbody-only' in sys.argv and not relative.startswith('Colorimetry/'):continue
        if '--grating-only' in sys.argv and not relative.startswith('Diffractives/'):continue
        if '--fringes-control' in sys.argv:
            if not relative.startswith('Diffractives/'):continue
            relative='Diffractives/Diffraction grating fringes.zmx'
        original=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'/relative
        raw=original.read_bytes();text=raw.decode('utf-16' if raw[:2]==b'\xff\xfe' else 'utf-8-sig')
        settings=next(line.split()[1:] for line in text.splitlines() if line.startswith('NSCD '))
        print('START '+relative,flush=True);start=time.perf_counter()
        with tempfile.TemporaryDirectory(prefix='nsc-original-') as scratch:
            copied=Path(scratch)/original.name;shutil.copyfile(original,copied)
            system=app.PrimarySystem
            if not system.LoadFile(str(copied),False):raise RuntimeError('Native original load failed')
            if '--source-ray-control' in sys.argv:
                source=system.NCE.GetObjectAt(1)
                source.ChangeType(source.GetObjectTypeSettings(api.Editors.NCE.ObjectType.SourceRay))
                for parameter,value in enumerate([1,1,1,1,0,0,0,1,0],1):
                    cell=source.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(parameter)))
                    if str(cell.DataType)=='Integer':cell.IntegerValue=int(value)
                    else:cell.DoubleValue=float(value)
            if '--reflection-audit' in sys.argv:
                number=system.NCE.NumberOfObjects+1
                system.NCE.InsertNewObjectAt(number)
                detector=system.NCE.GetObjectAt(number)
                detector.ChangeType(detector.GetObjectTypeSettings(api.Editors.NCE.ObjectType.DetectorRectangle))
                detector.ZPosition=-30;detector.Material='ABSORB'
                for parameter,value in enumerate([50,50,25,25],1):
                    cell=detector.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(parameter)))
                    if str(cell.DataType)=='Integer':cell.IntegerValue=int(value)
                    else:cell.DoubleValue=float(value)
            trace=system.Tools.OpenNSCRayTrace()
            try:
                trace.SplitNSCRays=settings[6]=='1';trace.UsePolarization=settings[7]=='1';trace.ScatterNSCRays=settings[8]=='1'
                trace.IgnoreErrors='--ignore-errors' in sys.argv
                trace.SaveRays=False
                if trace.SaveRays:trace.SaveRaysFile=str(output/'native-grating-paths.zrd')
                trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                status=dict(succeeded=trace.Succeeded,sourceEnergy=trace.GetTotalRayEnergy(),deadRayErrors=trace.DeadRayErrors,
                    deadRayThreshold=trace.DeadRayThreshold,progress=trace.Progress,error=str(trace.ErrorMessage),
                    split=trace.SplitNSCRays,polarized=trace.UsePolarization,scatter=trace.ScatterNSCRays,ignoreErrors=trace.IgnoreErrors,
                    referenceEligible=bool(trace.Succeeded and trace.DeadRayErrors==0))
            finally:trace.Close()
            detectors=[]
            for number in range(1,system.NCE.NumberOfObjects+1):
                obj=system.NCE.GetObjectAt(number)
                if str(obj.Type) not in ('DetectorRectangle','DetectorColor'):continue
                if str(obj.Type)=='DetectorColor':
                    grid=system.NCE.GetAllColorDetectorDataSafe(number,False,1)
                    ok,hits=system.NCE.GetColorDetectorData(number,-3,False,1,0,0.,0.)
                    width=obj.GetObjectCell(api.Editors.NCE.ObjectColumn.Par3).IntegerValue
                    height=obj.GetObjectCell(api.Editors.NCE.ObjectColumn.Par4).IntegerValue
                    flux=[]
                    for pixel in range(1,width*height+1):
                        valid,power=system.NCE.GetColorDetectorData(number,pixel,False,1,0,0.,0.)
                        if not valid:raise RuntimeError('Native color pixel readback failed')
                        flux.append(float(power))
                else:
                    grid=system.NCE.GetAllDetectorDataSafe(number,0)
                    ok,hits=system.NCE.GetDetectorData(number,-3,0,0.)
                    width=grid.GetLength(1);height=grid.GetLength(0);flux=[float(v) for v in grid]
                if not ok or grid is None:raise RuntimeError('Native detector readback failed')
                safe=[float(v) for v in grid]
                detectors.append(dict(number=number,type=str(obj.Type),hits=int(hits),shape=[height,width],flux=flux,
                    rawSafeShape=[grid.GetLength(0),grid.GetLength(1)],safeMaximumPixelDifference=max(abs(a-b) for a,b in zip(safe,flux))))
            result=dict(file=relative,sha256=hashlib.sha256(raw).hexdigest(),version=[app.ZOSMajorVersion,app.ZOSMinorVersion,app.ZOSSPVersion],
                settings=settings,seconds=time.perf_counter()-start,trace=status,detectors=detectors,detectorReadProtocol='RectangleData0/ColorData1PixelNumber')
            if '--capture-paths' in sys.argv:
                import System
                reader=system.Tools.OpenRayDatabaseReader()
                try:
                    reader.ZRDFile=str(output/'native-grating-paths.zrd');reader.RunAndWaitForCompletion();data=reader.GetResults()
                    if data is None:raise RuntimeError('Native ZRD read failed')
                    def read(name):
                        method=next(m for m in data.GetType().GetMethods() if m.Name==name)
                        parameters=method.GetParameters()
                        arguments=System.Array[System.Object]([System.Activator.CreateInstance(p.ParameterType.GetElementType()) for p in parameters])
                        valid=method.Invoke(data,arguments)
                        return bool(valid),{p.Name:(str(v) if v is not None and p.ParameterType.GetElementType().IsEnum else v) for p,v in zip(parameters,arguments)}
                    rays=[]
                    while True:
                        valid,ray=read('ReadNextResult')
                        if not valid:break
                        segments=[]
                        while True:
                            valid,segment=read('ReadNextSegmentFull')
                            if not valid:break
                            segments.append(segment)
                        rays.append(dict(result=ray,segments=segments))
                    result['nativeRayPaths']=rays
                finally:reader.Close()
            suffix='-ignore-errors-control' if '--ignore-errors' in sys.argv else ''
            if '--source-ray-control' in sys.argv:
                result['control']='Original optics; only source type replaced by one +Z SourceRay at the global origin, 1 W, wavelength 1'
                filename='native-fringes-source-ray-control.json' if '--fringes-control' in sys.argv else 'native-grating-source-ray-control.json'
                if '--reflection-audit' in sys.argv:filename='native-fringes-power-audit.json'
            else:filename='native-'+original.stem+suffix+'.json'
            (output/filename).write_text(json.dumps(result),encoding='utf8')
            print('DONE '+relative+' '+str(result['seconds']),flush=True)
finally:app.CloseApplication()


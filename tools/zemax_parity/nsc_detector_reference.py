"""Capture original ray budgets, per-pixel rectangle detector flux and hit count with ZOS-API."""
import argparse
import json
import math
import shutil
import tempfile
from pathlib import Path

from zosapi_export import DEFAULT_ZEMAX_DIRECTORY, load_zosapi


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('lens', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--ignore-errors', action='store_true', help='Continue past rays that reach the native interaction limit')
    parser.add_argument('--expected-energy',type=float,help='Check full launched energy in system source units')
    args = parser.parse_args()
    api = load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
    app = api.ZOSAPI_Connection().CreateNewApplication()
    if app is None:
        raise RuntimeError('OpticStudio server unavailable')
    try:
        if not app.IsValidLicenseForAPI:
            raise RuntimeError('OpticStudio API license unavailable')
        app.ShowChangesInUI = False
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / args.lens.name
            shutil.copyfile(args.lens, path)
            system = app.PrimarySystem
            if not system.LoadFile(str(path), False):
                raise RuntimeError('LoadFile failed')
            raw = path.read_bytes()
            text = raw.decode('utf-16') if raw.startswith((b'\xff\xfe',b'\xfe\xff')) else raw.decode('utf-8-sig')
            settings = next(line.split()[1:] for line in text.splitlines() if line.startswith('NSCD '))
            trace = system.Tools.OpenNSCRayTrace()
            try:
                trace.SplitNSCRays = settings[6] == '1'
                trace.UsePolarization = settings[7] == '1'
                trace.ScatterNSCRays = settings[8] == '1'
                trace.IgnoreErrors = args.ignore_errors
                trace.SaveRays = False
                trace.ClearDetectors(0)
                trace.RunAndWaitForCompletion()
                status = dict(launchedEnergy=trace.GetTotalRayEnergy(), deadRayErrors=trace.DeadRayErrors,
                              deadRayThreshold=trace.DeadRayThreshold, error=str(trace.ErrorMessage), progress=trace.Progress,
                              ignoreErrors=trace.IgnoreErrors, rayMultiplier=trace.RayMultiplier,
                              usePolarization=trace.UsePolarization, splitNSCRays=trace.SplitNSCRays, scatterNSCRays=trace.ScatterNSCRays)
                if args.expected_energy is not None and not math.isclose(status['launchedEnergy'],args.expected_energy,rel_tol=1e-8):
                    raise RuntimeError(f"Incomplete trace: launched {status['launchedEnergy']} of {args.expected_energy}")
                if status['deadRayErrors'] > 0 and not args.ignore_errors:
                    raise RuntimeError(f"Native source trace stopped on geometry errors; declared source energy is not a completed-ray count: {status}")
                if not trace.Succeeded:
                    raise RuntimeError(str(trace.ErrorMessage))
            finally:
                trace.Close()
            detectors = {}
            for i in range(1, system.NCE.NumberOfObjects+1):
                obj = system.NCE.GetObjectAt(i)
                if str(obj.Type) != 'DetectorRectangle':
                    continue
                grid = system.NCE.GetAllDetectorDataSafe(i,0)
                ok,hits = system.NCE.GetDetectorData(i,-3,0,0.)
                if not ok or grid is None:
                    raise RuntimeError('Detector data unavailable')
                detectors[i] = {'hits':int(hits),'shape':[grid.GetLength(0),grid.GetLength(1)],
                                'flux':[float(x) for x in grid]}
            if not detectors:
                raise RuntimeError('No rectangular detector in reference')
            args.output.write_text(json.dumps({'version':[app.ZOSMajorVersion,app.ZOSMinorVersion,app.ZOSSPVersion],
                'file':path.name,'trace':status,'detectors':detectors}),encoding='utf8')
    finally:
        app.CloseApplication()


if __name__ == '__main__':
    main()

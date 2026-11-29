"""Capture image-space real rays for mixed-mode designs from a private OpticStudio instance."""
import argparse
import json
import math
import shutil
import tempfile
from pathlib import Path

from zosapi_export import DEFAULT_ZEMAX_DIRECTORY, load_zosapi


def shaded_bounds(system, scale):
    """Return visible NSC object extents in the image frame, in millimeters."""
    result = {}
    for config in range(1, system.MCE.NumberOfConfigurations + 1):
        system.MCE.SetCurrentConfiguration(config)
        tool = system.Tools.OpenShadedModelVisualizationExport()
        try:
            tool.RunAndWaitForCompletion()
            mesh = tool.GetResults()
            frame=system.LDE.GetGlobalMatrix(system.LDE.NumberOfSurfaces-1,*([0.]*12))
            if not frame[0]:
                raise ValueError("Image coordinate frame unavailable")
            rot=frame[1:10]; origin=frame[10:13]
            bounds = {}
            for s, obj, x, y, z in zip(mesh.SurfaceIndex.Data, mesh.ObjectIndex.Data,
                                        mesh.XCoords.Data, mesh.YCoords.Data, mesh.ZCoords.Data):
                if obj == 0:
                    continue
                key = f"{int(s)}/{int(obj)}"
                dx,dy,dz=x-origin[0],y-origin[1],z-origin[2]
                xyz=tuple(scale*(rot[i]*dx+rot[3+i]*dy+rot[6+i]*dz) for i in range(3))
                if key not in bounds:
                    bounds[key] = [*xyz, *xyz]
                else:
                    b = bounds[key]
                    for j in range(3):
                        b[j] = min(b[j], xyz[j])
                        b[3+j] = max(b[3+j], xyz[j])
            result[str(config)] = bounds
        finally:
            tool.Close()
    return result


def capture(system, api, path, scratch, edited=False, shade=False):
    copy = Path(scratch) / path.name
    shutil.copyfile(path, copy)
    if not system.LoadFile(str(copy), False):
        raise ValueError("LoadFile failed")
    from nsc_object_reference import read_groups, capture as edit_and_reopen
    groups = read_groups(copy)
    first_group = min(groups)
    edit = None
    if edited:
        edit_and_reopen(system, path, scratch, shift_first_free=True)
        offset = 0
        for group in groups.values():
            for index, obj in enumerate(group):
                free = next((c for c in range(3) if obj["free"][c]), None)
                if free is not None:
                    edit = dict(number=offset+index+1, column=free+1, value=obj["pose"][free]+0.125)
                    break
            if edit:
                break
            offset += len(group)
    image = system.LDE.NumberOfSurfaces - 1
    scale = {"Millimeters": 1., "Centimeters": 10., "Meters": 1000., "Inches": 25.4}[str(system.SystemData.Units.LensUnits)]
    if shade:
        return {"bounds": shaded_bounds(system, scale), "edit": edit}
    rows = []
    for config in range(1, system.MCE.NumberOfConfigurations + 1):
        system.MCE.SetCurrentConfiguration(config)
        tool = system.Tools.OpenBatchRayTrace()
        try:
            frames = {}
            def frame_at(surface):
                if surface not in frames:
                    matrix = system.LDE.GetGlobalMatrix(surface, *([0.] * 12))
                    if not matrix[0]:
                        raise ValueError("Missing LDE coordinate frame")
                    frames[surface] = matrix[1:10], matrix[10:13]
                return frames[surface]
            def world(surface, xyz):
                rot, offset = frame_at(surface)
                return [offset[i] + sum(rot[i*3+j]*xyz[j] for j in range(3)) for i in range(3)]
            def last_segment(wave, args, xyz):
                end = world(image, xyz)
                for surface in range(image-1, first_group, -1):
                    at = tool.SingleRayNormUnpol(api.Tools.RayTrace.RaysType.Real,surface,wave,*args,False,0,0,*([0.]*11))
                    if not at[0] or at[1] or at[2]:
                        return None
                    delta = [a-b for a,b in zip(end,world(surface,at[3:6]))]
                    length = math.sqrt(sum(v*v for v in delta))
                    if length*scale > 1e-7:
                        rot, _ = frame_at(image)
                        return [sum(rot[i*3+j]*delta[i] for i in range(3))/length for j in range(3)]
                return None
            for wave in range(1, system.SystemData.Wavelengths.NumberOfWavelengths + 1):
                fields = system.SystemData.Fields
                # Normalized inputs are specified directly on both sides, independently of the editor field list.
                for hx, hy in ([(0.,0.), (0.,.65)] if fields.NumberOfFields > 1 else [(0.,0.)]):
                    probes = [(0.,0.),(.31,.17),(-.37,.21),(.12,-.43),(-.08,.72)]
                    primary_count = len(probes)
                    any_hit = False
                    for ix, (px, py) in enumerate(probes):
                        args = (hx,hy,px,py)
                        out = tool.SingleRayNormUnpol(api.Tools.RayTrace.RaysType.Real,image,wave,*args,False,0,0,*([0.]*11))
                        if not out[0]:
                            raise ValueError("SingleRayNormUnpol failed")
                        row = dict(config=config,wave=wave,launch=args,error=out[1],vignette=out[2])
                        if not row["error"] and not row["vignette"]:
                            row.update(xyz=[float(v)*scale for v in out[3:6]],lmn=list(out[6:9]), incomingSegment=last_segment(wave,args,out[3:6]))
                            def opl(surface):
                                return system.MFE.GetOperandValue(api.Editors.MFE.MeritOperandType.OPTH,surface,wave,*args,0.,0.)*scale
                            start = max(0,first_group-1)
                            row["oplFromSurface"] = start
                            row["oplMm"] = opl(image) - (opl(start) if start else 0.)
                            any_hit = True
                        rows.append(row)
                        if ix == primary_count-1 and not any_hit:
                            # Search the pupil for a transmitted ray when the ordinary five
                            # probes are all blocked. Record misses as well as hits.
                            probes.extend((i/8., j/8.) for i in range(-7, 8) for j in range(-7, 8)
                                          if 0 < i*i+j*j <= 64)
                        if ix >= primary_count and any_hit:
                            break
        finally:
            tool.Close()
    return dict(file=path.name,firstGroup=first_group,image=image,edit=edit,rows=rows)


def main():
    parser=argparse.ArgumentParser()
    parser.add_argument("root",type=Path)
    parser.add_argument("catalog",type=Path)
    parser.add_argument("output",type=Path)
    parser.add_argument("--edited",action="store_true")
    parser.add_argument("--shaded-bounds",action="store_true")
    args=parser.parse_args()
    files=[r["file"] for r in json.loads(args.catalog.read_text(encoding="utf-8-sig")) if "MixedModePorts" in r["blockers"]]
    api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
    app=api.ZOSAPI_Connection().CreateNewApplication()
    if not app or not app.IsValidLicenseForAPI: raise RuntimeError("OpticStudio API license unavailable")
    results={}
    try:
        app.ShowChangesInUI=False
        with tempfile.TemporaryDirectory() as tmp:
            for name in files:
                try: results[name]=capture(app.PrimarySystem,api,args.root/name,tmp,args.edited,args.shaded_bounds)
                except Exception as exc: results[name]={"error":str(exc)}
        args.output.parent.mkdir(parents=True,exist_ok=True)
        args.output.write_text(json.dumps(results,allow_nan=False),encoding="utf-8")
        failed={n:r["error"] for n,r in results.items() if "error" in r}
        print(len(results),"systems,",sum(len(r.get("rows",[])) for r in results.values()),"rays;",len(failed),"capture errors", next(iter(failed.values()),""))
    finally:
        app.CloseApplication()


if __name__ == "__main__":
    main()

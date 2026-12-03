"""Convert the saved OpticStudio sample windows to native workspace metadata."""
import argparse
import hashlib
import json
import math
import re
import shutil
import struct
import xml.etree.ElementTree as ET
from pathlib import Path

from sequential_example_coatings import ExampleCoatings

ASSETS = Path(__file__).resolve().parents[1] / "src/OpticalSystemDesign.App/Assets/SequentialExamples"
EDITORS = {
    "Lens Data": "lens-editor", "Merit Function Editor": "optimization",
    "Multi-Configuration Editor": "multi-configuration", "Tolerance Data Editor": "tolerancing",
}
# Numeric identities are independent of translated captions, transient progress and copy numbers.
WINDOWS = {
    302: "viewer-2d", 303: "viewer-3d", 307: "solid-model", 308: "optical-drawing",
    320: "Ray Fan", 321: "Optical Path Difference", 330: "Spot Diagram",
    332: "Full Field Spot Diagram", 333: "Matrix Spot Diagram", 334: "Configuration Matrix Spot Diagram",
    340: "MTF", 342: "FFT Surface MTF", 345: "Huygens MTF", 347: "Huygens Surface MTF",
    360: "PSF", 361: "FFT PSF Cross Section", 362: "FFT Line Edge Spread", 363: "Huygens PSF",
    370: "Wavefront Map", 371: "Interferogram", 372: "Foucault Analysis", 390: "RMS vs Field",
    392: "RMS vs Wavelength", 400: "Diffraction Encircled Energy", 401: "Encircled Energy",
    402: "Geometric Line Edge Spread", 410: "Relative Illumination", 411: "Vignetting Diagram",
    420: "Geometric Image Analysis", 421: "Geometric Bitmap Image Analysis", 425: "Image Simulation",
    440: "Field Curvature and Distortion", 441: "Grid Distortion", 442: "Footprint Diagram",
    443: "Axial Aberration", 444: "Lateral Color", 446: "Color Focus Shift",
    450: "Seidel Coefficients", 452: "Zernike Standard", 464: "Cardinal Points Data",
    472: "material-internal-transmission", 481: "Polarization Pupil Map",
    500: "Reflection vs. Angle", 501: "Transmission vs. Angle",
    504: "Phase vs. Angle", 507: "Transmission vs. Wavelength",
    482: "Polarization Transmission", 483: "Polarization Phase Aberration", 1122: "Prescription Report",
}


def read_lens(path):
    data = path.read_bytes()
    return data.decode("utf-16" if data.startswith((b"\xff\xfe", b"\xfe\xff")) else "latin-1")


def fields(data):
    pos = 0
    while pos < len(data):
        tag, _, size = struct.unpack_from("<III", data, pos)
        pos += 12
        if size > len(data) - pos:
            raise ValueError("Truncated window record")
        yield tag, data[pos:pos + size]
        pos += size


def geometric_image_settings(blob, lens_unit_mm, angular_fields):
    """Read the known uniform-source, nonpolarized version-2000 GIA fields.

    Display IDs 3/4/6 are gray, false color and ray spots respectively. Unsupported
    options remain explicitly unavailable rather than acquiring new defaults.
    """
    if len(blob) < 368 or struct.unpack_from('<2i', blob) != (2000, 420):
        raise ValueError('Unrecognized geometric image settings')
    p = struct.unpack_from('<20i', blob)
    field, detector, na, power = struct.unpack_from('<4d', blob, 80)
    source = blob[112:368].decode('utf-16le').split('\0')[0]
    settings = {'SourceFile': source, 'DetectorPixels': '0'}
    displays = {3: 'GrayScale', 4: 'FalseColor', 6: 'SpotDiagram'}
    if (p[8] not in displays or any(p[11:15]) or na != 0 or power != 1):
        settings['_ImportedGeometricImageSettingsUnsupported'] = 'true'
        return settings
    if (not all(math.isfinite(v) for v in (field, detector, lens_unit_mm))
            or field < 0 or detector <= 0 or lens_unit_mm <= 0 or p[5] < -1
            or p[6] < 0 or p[10] < 1 or not 1 <= p[7] <= 1024 or not 1 <= p[9] <= 5000):
        raise ValueError('Invalid geometric image settings')
    settings.update(FieldHeight=str(field if angular_fields else field * lens_unit_mm),
                    DetectorPixels=str(p[7]), DetectorWidthMm=str(detector * lens_unit_mm),
                    RaysX1000=str(p[9]), FieldNumber=str(p[10]), WavelengthNumber=str(p[6]),
                    SurfaceNumber=str(0 if p[5] == -1 else p[5]), DisplayAs=displays[p[8]])
    return settings


def image_settings(blob):
    version, kind = struct.unpack_from("<ii", blob)
    if (version, kind) != (2001, 425):
        raise ValueError("Unrecognized image simulation settings")
    params = struct.unpack_from("<28i", blob)
    pitch, height = struct.unpack_from("<dd", blob, 112)
    source = blob[144:400].decode("utf-16le").split("\0")[0]
    settings = {"PsfGridColumns": str(params[8]), "PsfGridRows": str(params[9]),
                "DetectorXPixels": str(params[6]), "DetectorYPixels": str(params[7]),
                "PixelSize": str(pitch), "FieldHeight": str(height), "FieldNumber": str(params[10]),
                "UsePolarization": str(bool(params[17])).lower(),
                "SourceRotation": ("无", "90°", "180°", "270°")[params[13]],
                "AberrationMode": {0: "无", 1: "几何的", 2: "衍射"}[params[21]],
                "DisplayAs": {0: "仿真图", 1: "源位图", 2: "PSF 网格"}[params[18]]}
    if params[23]:
        settings["Oversampling"] = f"{1 << params[23]} x"
    if source:
        settings.update(SourceMode="外部位图", SourceFile=source)
    return settings


def polarization_pupil_settings(blob, configuration):
    version, kind, _, _, _, wave, field, _ = struct.unpack_from("<8i", blob)
    if (version, kind) != (2000, 481):
        raise ValueError("Unrecognized polarization pupil settings")
    jx, jy, phase_x, phase_y = struct.unpack_from("<4d", blob, 32)
    return {"Configuration": str(configuration) if configuration else "Current",
            "WavelengthNumber": str(wave), "FieldNumber": str(field),
            "UseSystemPolarization": "false", "Jx": str(jx), "Jy": str(jy),
            "XPhase": str(phase_x), "YPhase": str(phase_y)}


def spot_settings(blob):
    params = struct.unpack_from("<27i", blob)
    if params[:2] != (2000, 330):
        raise ValueError("Unrecognized standard spot settings")
    result = {"RayDensity": str(params[7]), "UseSymbols": str(bool(params[17])).lower(),
            "DirectionCosines": str(bool(params[19])).lower(), "UsePolarization": str(bool(params[18])).lower(),
            "IgnoreLateralColor": str(bool(params[11])).lower(), "ShowAiryDisk": str(bool(params[26])).lower(),
            "ColorRaysBy": ("视场", "波长")[params[21]]}
    if params[5] in (0, 1):
        result["Pattern"] = ("矩形", "六边")[params[5]]
    if params[16] in (0, 1):
        result["Reference"] = ("主光线", "质心")[params[16]]
    return result


def layout_3d_settings(blob, configuration_count=1):
    params = struct.unpack_from("<27i", blob)
    if params[:2] != (2000, 303):
        raise ValueError("Unrecognized 3D layout settings")
    result = dict(FirstSurface=str(params[6]), LastSurface=str(params[7]),
                  RayCount=str(params[8]), FieldNumber=str(params[9]), WavelengthNumber=str(params[10]),
                  ColorMode=("Field", "WaveNumber", "Configuration", "Wavelength")[params[14]],
                  RayPattern=("XYFan", "XFan", "YFan")[params[16]],
                  DeleteVignetted=str(bool(params[26])).lower())
    if struct.unpack_from("<3d", blob, 72) == (0, 0, 0):
        result["ViewPreset"] = "Front"
    # Version 2000 stores display offsets in lens units, followed later by
    # ushort selection flags: All, Current, then one flag per configuration.
    selected = struct.unpack_from(f"<{configuration_count + 2}H", blob, 1356)
    if any(value not in (0, 1) for value in selected) or sum(selected) != 1:
        raise ValueError("Unsupported 3D configuration selection; do not substitute All or Current")
    choice = selected.index(1)
    result["Configuration"] = "All" if choice == 0 else "Current" if choice == 1 else str(choice - 1)
    result["ConfigurationArrangement"] = "Overlay"
    for axis, value in zip("XYZ", struct.unpack_from("<3d", blob, 112)):
        if not math.isfinite(value):
            raise ValueError("Non-finite 3D configuration display offset")
        result["ConfigurationOffset" + axis] = format(value, ".17g")
    return result


def read_workspace(path, images, used_images, lens, coatings):
    records = {}
    layout = None
    for tag, payload in fields(path.read_bytes()):
        if tag == 86 and payload.strip(b"\0"):
            layout = ET.fromstring(payload.decode("utf-16le").rstrip("\0"))
        if tag == 15:
            f = dict(fields(payload))
            guid = f[27].decode("utf-16le").rstrip("\0")
            kind = int.from_bytes(f[16], "little")
            window = {"kind": WINDOWS.get(kind, "unavailable"), "id": guid}
            if kind == 425:
                window["settings"] = image_settings(f[22])
            elif kind == 330:
                window["settings"] = spot_settings(f[22])
            elif kind == 303:
                match = re.search(r"^MNUM\s+(\d+)", read_lens(lens), re.MULTILINE)
                window["settings"] = layout_3d_settings(f[22], int(match[1]) if match else 1)
            elif kind == 481:
                window["settings"] = polarization_pupil_settings(f[22], int.from_bytes(f[23], "little"))
            elif kind in (500, 501, 504, 507):
                header = struct.unpack_from("<8i5d", f[22])
                if header[0] != 2000 or header[1] != kind or header[7] != kind:
                    raise ValueError(f"Unknown coating settings in {path}")
                surface, minimum, maximum, angle = header[5], header[8], header[9], header[12]
                settings = {"SurfaceIndex": str(surface)}
                band = None
                if kind == 507:
                    band = (minimum*1000, maximum*1000)
                    settings.update(MinimumWavelengthNm=str(band[0]), MaximumWavelengthNm=str(band[1]), IncidenceAngle=str(angle))
                else:
                    settings.update(MinimumAngle=str(minimum), MaximumAngle=str(maximum))
                if design := coatings.save(lens, surface, band):
                    settings["CoatingFile"] = design
                window["settings"] = settings
            elif kind == 308:
                window["settings"] = {"FrontSurface": str(struct.unpack_from("<i", f[22], 20)[0])}
            elif kind in (420, 421):
                offset = 112 if kind == 420 else 92
                source = f[22][offset:offset + 256].decode("utf-16le").split("\0")[0]
                if source:
                    window["settings"] = {"SourceFile": source}
                    if kind == 420:
                        lines = read_lens(lens).splitlines()
                        units = next(line.split()[1].upper() for line in lines if line.startswith("UNIT "))
                        mm = next(scale for scale, names in (
                            (1, ("MM", "MILLIMETER", "MILLIMETERS")),
                            (10, ("CM", "CENTIMETER", "CENTIMETERS")), (1000, ("M", "METER", "METERS")),
                            (25.4, ("IN", "INCH", "INCHES")),
                            (.001, ("UM", "MICRON", "MICRONS", "MICROMETER", "MICROMETERS")),
                            (.000001, ("NM", "NANOMETER", "NANOMETERS"))) if units in names)
                        field_type = next(int(line.split()[1]) for line in lines if line.startswith("FTYP "))
                        window["settings"] = geometric_image_settings(f[22], mm, field_type == 0)
            settings = window.get("settings", {})
            if name := settings.get("SourceFile"):
                image = images[name.casefold()]
                settings["SourceFile"] = image.name
                if kind == 425:
                    if image.suffix.lower() == ".bmp":
                        width, height = struct.unpack_from("<ii", image.read_bytes(), 18)
                        height = abs(height)
                    else:
                        width = height = int(image.read_bytes().splitlines()[0])
                    settings.update(ImageWidth=str(width), ImageHeight=str(height))
                    if settings["DisplayAs"] != "PSF 网格":
                        # Interactive convolution and detector raster limits, at native field extent.
                        dx, dy = int(settings["DetectorXPixels"]), int(settings["DetectorYPixels"])
                        # Default RGB image simulation uses three basis terms, a mean
                        # and scatter pass per 32x32 kernel. Source-only display skips convolution.
                        pixel_limit = 1_048_576 if settings["DisplayAs"] == "源位图" else 6_000_000_000 // (3 * 32**2 * 5)
                        factor = next(n for n in (1, 2, 4, 8)
                                      if ((width+n-1)//n) * ((height+n-1)//n) <= pixel_limit
                                      and ((dx+n-1)//n) * ((dy+n-1)//n) <= pixel_limit)
                        if factor > 1:
                            settings["PreviewReduction"] = str(factor)
                used_images.add(image)
            records[guid] = window
    if layout is None:
        # Some files retain the ordered window records without a docking tree.
        if any(w["kind"] == "unavailable" for w in records.values()):
            raise ValueError(f"Unidentified window without a saved caption in {path}")
        return {"windows": [{"kind": "lens-editor"}, *records.values()]}

    seen = set()

    def node(element, parent_orientation=None):
        if element.tag == "LayoutDocumentPane":
            windows = []
            selected = 0
            for doc in element.findall("LayoutDocument"):
                key = doc.attrib["WindowId"]
                if key in EDITORS:
                    window = {"kind": EDITORS[key]}
                else:
                    window = records[key].copy()
                    seen.add(key)
                    title = re.sub(r"\s+- (?:Working|Rendering).*", "", doc.attrib["Title"])
                    if window["kind"] == "unavailable":
                        window["title"] = re.sub(r"^\d+:\s*", "", title)
                    elif suffix := re.search(r"\s(\d+)$", title):
                        window["suffix"] = suffix.group(1)
                if doc.get("IsSelected") == "True":
                    selected = len(windows)
                if doc.get("IsLastFocusedDocument") == "True":
                    window["focused"] = True
                windows.append(window)
            if not windows:
                return None
            result = {"windows": windows}
            if selected:
                result["selected"] = selected
        elif element.tag in {"RootPanel", "LayoutDocumentPaneGroup"}:
            direction = element.get("Orientation", "Horizontal")
            children = [part for c in element if (part := node(c, direction)) is not None]
            if not children:
                return None
            result = children[0] if len(children) == 1 else {"direction": direction, "children": children}
        else:
            return None
        axis = "DockWidth" if parent_orientation == "Horizontal" else "DockHeight"
        size = element.get(axis, "*")
        if size.endswith("*") and size != "*":
            result["weight"] = float(size[:-1])
        return result

    root = node(layout.find("RootPanel"))
    if seen != records.keys():
        raise ValueError(f"Unaccounted analysis windows in {path}: {records.keys() - seen}")
    return root


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path, help="Original Samples/Sequential directory")
    parser.add_argument("--images", type=Path, help="Original Zemax IMAFiles directory")
    parser.add_argument("--coatings", type=Path, help="Source COATING.DAT")
    args = parser.parse_args()
    coatings = ExampleCoatings(args.coatings or args.source.parent.parent / "Coatings/COATING.DAT", ASSETS)
    catalog = json.loads((ASSETS / "index.json").read_text(encoding="utf-8-sig"))
    result = []
    image_dir = args.images or args.source.parent.parent / "IMAFiles"
    images = {f.name.casefold(): f for f in image_dir.iterdir() if f.is_file()}
    used_images = set()
    for entry in catalog["Files"]:
        relative = entry["RelativePath"]
        sidecar = (args.source / relative).with_suffix(".ZDA")
        if not sidecar.exists():
            sidecar = next(f for f in sidecar.parent.iterdir() if f.name.casefold() == sidecar.name.casefold())
        workspace = read_workspace(sidecar, images, used_images, args.source / relative, coatings)
        result.append((relative, {"sourceSha256": hashlib.sha256(sidecar.read_bytes()).hexdigest(), "layout": workspace}))
    # One independently reviewable record per original file.
    (ASSETS / "Images").mkdir(exist_ok=True)
    for image in used_images:
        shutil.copyfile(image, ASSETS / "Images" / image.name)
    rows = [json.dumps(k, ensure_ascii=False) + ": " + json.dumps(v, ensure_ascii=False, separators=(",", ":")) for k, v in result]
    (ASSETS / "workspaces.json").write_text("{\n  " + ",\n  ".join(rows) + "\n}\n", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    main()

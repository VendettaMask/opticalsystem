"""Compare saved free pose columns against an independent OpticStudio server for each NSC group."""
import argparse
import json
import shutil
import tempfile
from pathlib import Path

from zosapi_export import load_zosapi, DEFAULT_ZEMAX_DIRECTORY


def read_groups(path):
    raw = path.read_bytes()
    if raw.startswith((b'\xff\xfe', b'\xfe\xff')):
        text = raw.decode('utf-16')
    elif b'\0' in raw[:100]:
        text = raw.decode('utf-16-le' if raw[1] == 0 else 'utf-16-be')
    else:
        text = raw.decode('utf-8-sig', errors='replace')
    groups = {}
    for line in text.splitlines():
        cells = line.split()
        if not cells:
            continue
        if cells[0] == 'SURF':
            surface = int(cells[1])
        if cells[0] == 'NSOH':
            row = {'type': cells[1], 'free': [True] * 6}
            groups.setdefault(surface, []).append(row)
        if cells[0] == 'NSOP':
            row['pose'] = [float(x) for x in cells[1:7]]
        if cells[0] == 'NSOV':
            row['free'] = [int(x) in (0, 1) for x in cells[1:7]]
    return groups


def capture(system, path, temporary, shift_first_free=False):
    groups = read_groups(path)
    copy = Path(temporary) / path.name
    shutil.copyfile(path, copy)
    if not system.LoadFile(str(copy), False):
        raise RuntimeError('LoadFile failed')
    if shift_first_free:
        for surface, rows in groups.items():
            matched = next(((i, c) for i,row in enumerate(rows, 1) for c in range(3) if row['free'][c]), None)
            if matched is None:
                continue
            i, c = matched
            editor = system.NCE
            if str(system.Mode) == 'Sequential' and not editor.SetActiveSurface(surface):
                raise RuntimeError('Cannot select NSC group for edit')
            obj = editor.GetObjectAt(i)
            key = ('XPosition','YPosition','ZPosition')[c]
            expected = rows[i-1]['pose'][c] + 0.125
            setattr(obj, key, expected)
            rows[i-1]['pose'][c] = expected
            saved = Path(temporary) / 'edited.zmx'
            system.SaveAs(str(saved))
            if not system.LoadFile(str(saved), False):
                raise RuntimeError('OpticStudio could not reopen the edited design')
            break
        else:
            raise RuntimeError('No free NSC position')
    results = []
    for surface, rows in groups.items():
        editor = system.NCE
        if str(system.Mode) == 'Sequential' and not editor.SetActiveSurface(surface):
            raise RuntimeError(f'SetActiveSurface({surface}) failed')
        if editor.NumberOfObjects != len(rows):
            raise RuntimeError(f'Surface {surface} expected {len(rows)} objects, got {editor.NumberOfObjects}')
        for index, row in enumerate(rows, 1):
            obj = editor.GetObjectAt(index)
            pose = [float(getattr(obj, key)) for key in ('XPosition','YPosition','ZPosition','TiltAboutX','TiltAboutY','TiltAboutZ')]
            delta = [abs(a-b) for a,b,f in zip(row['pose'],pose,row['free']) if f]
            matrix = list(editor.GetMatrix(index, *([0.] * 12)))
            if not matrix[0]:
                raise RuntimeError(f'GetMatrix failed for surface {surface}, object {index}')
            results.append(dict(surface=surface, number=index, type=str(obj.Type), pose=pose, matrix=list(matrix[1:]),
                                freeColumns=sum(row['free']), maxFreePoseError=max(delta, default=0.0)))
    return dict(mode=str(system.Mode), rows=results)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('catalog', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--shift-first-free', action='store_true')
    args = parser.parse_args()
    api = load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
    app = api.ZOSAPI_Connection().CreateNewApplication()
    if app is None:
        raise RuntimeError('OpticStudio standalone server unavailable')
    try:
        if not app.IsValidLicenseForAPI:
            raise RuntimeError('OpticStudio standalone license unavailable')
        app.ShowChangesInUI = False
        output = {'version':[app.ZOSMajorVersion,app.ZOSMinorVersion,app.ZOSSPVersion], 'files':{}}
        args.output.parent.mkdir(exist_ok=True, parents=True)
        for path in sorted(p for p in args.catalog.rglob('*') if p.suffix.lower()=='.zmx'):
            name = path.relative_to(args.catalog).as_posix()
            with tempfile.TemporaryDirectory() as tmp:
                try:
                    output['files'][name] = capture(app.PrimarySystem, path, tmp, args.shift_first_free)
                except Exception as exc:
                    output['files'][name] = {'error':str(exc)}
            args.output.write_text(json.dumps(output, ensure_ascii=False, indent=1), encoding='utf8')
    finally:
        app.CloseApplication()


if __name__ == '__main__':
    main()

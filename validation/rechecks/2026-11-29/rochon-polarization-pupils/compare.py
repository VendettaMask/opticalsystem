"""Compare local XY field magnitudes and pupil-integrated XYZ power at matched samples."""
from pathlib import Path
import csv
import json
import math
import re

ROOT = Path(__file__).resolve().parent


def compare(reference, actual):
    rows = {}
    lines = reference.read_text(encoding="utf-16").splitlines()
    percent = float(next(line.split(":")[1].strip("% ") for line in lines if line.startswith("透射:")))
    for line in lines:
        cols = line.split()
        if len(cols) == 7 and re.fullmatch(r"-?\d+\.\d+", cols[0]):
            x, y, ex, ey, intensity, _, angle = map(float, cols)
            rows[x, y] = ex, ey, intensity, angle
    with actual.open(encoding="utf8", newline="") as handle:
        reader = csv.DictReader(handle)
        local = {(float(r["x"]), float(r["y"])): r for r in reader}
    assert len(rows) == len(local) == 197 and rows.keys() == local.keys()
    power = 0
    ex_error = ey_error = xy_error = angle_error = 0.0
    for key, (ex, ey, xy, angle) in rows.items():
        r = local[key]
        ax, ay, total, orientation = map(float, [r["ex"], r["ey"], r["xyz_power"], r["orientation"]])
        ex_error = max(ex_error, abs(ex-ax))
        ey_error = max(ey_error, abs(ey-ay))
        xy_error = max(xy_error, abs(xy - ax*ax - ay*ay))
        if xy > 1e-12:
            angle_error = max(angle_error, abs(math.remainder(angle - orientation, 180)))
        power += total
    measured = 100 * power / len(local)
    return dict(pupil_samples=len(rows), native_percent=percent, workbench_percent=measured,
                percentage_point_difference=abs(percent-measured), max_abs_ex=ex_error,
                max_abs_ey=ey_error, max_abs_xy_intensity=xy_error, max_orientation_degrees=angle_error)


if __name__ == "__main__":
    results = {p.stem: compare(p, ROOT / "workbench" / (p.stem + ".csv"))
               for p in sorted((ROOT / "native").glob("*.txt"))}
    print(json.dumps(results, indent=2))

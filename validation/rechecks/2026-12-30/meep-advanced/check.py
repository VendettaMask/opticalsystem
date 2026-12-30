"""Compare managed replay to exported native rows. No product code reads this file."""
import csv
import math
import sys
from pathlib import Path

here = Path(__file__).resolve().parent
work = here.parents[3] / "artifacts" / "meep-adv-replay"
reference = here / "native.csv"
if len(sys.argv) == 2:
    logs = Path(sys.argv[1])
    extracted = []
    for file, prefix, names in [
        ("advanced", "", ["steps", "surface", "density", "radiation"]),
        ("harminv", "", ["mode", "mode"]),
        ("nonlinear", "n", ["steps", "surface", "density", "radiation"]),
        ("cw", "", ["cw"] * 6),
        ("modes", "m", ["steps", "surface", "radiation", "coefficient", "coefficient"]),
    ]:
        path = logs / (file + (".native.txt" if logs.resolve() == here else ".log"))
        lines = path.read_text(encoding="utf-8-sig").splitlines()
        for name in names:
            row = next(line for line in lines if line.startswith(name + ","))
            lines.remove(row)
            extracted.append(("" if name == "coefficient" else prefix) + row.removesuffix("+0.0i"))
    if logs.resolve() == here:
        if reference.read_text(encoding="ascii").splitlines() != extracted:
            raise ValueError("native.csv differs from original output")
    else:
        reference = work / "native.csv"
        reference.write_text("\n".join(extracted) + "\n", encoding="ascii")

limits = {
    "steps": [0],
    "cw": [1e-7] * 6,
    "coefficient": [1e-10] * 5,
    "surface": [1e-12] * 4,
    "density": [2e-10, 1e-6, 1e-6, 1e-12, 1e-12],
    "radiation": [1e-12] * 12,
    "mode": [1e-11, 1e-11, 1e-7, 1e-10, 1e-10, 1e-11],
}
def read(path):
    with path.open(encoding="utf-8-sig") as stream:
        return list(csv.reader(stream))

count = 0
with (work / "comparison.csv").open("w", encoding="ascii", newline="") as report:
    writer = csv.writer(report)
    writer.writerow(["row", "key", "component", "original", "managed", "absolute_error", "limit"])
    for i, (expected, result) in enumerate(zip(read(reference), read(work / "managed.csv"), strict=True)):
        key = expected[0]
        if key != result[0]:
            raise ValueError((key, result[0]))
        base = key if key in limits else key[1:]
        for j, (ref, val, limit) in enumerate(zip(expected[1:], result[1:], limits[base], strict=True)):
            error = abs(float(ref) - float(val))
            writer.writerow([i, key, j, ref, val, error, limit])
            if not math.isfinite(error) or error > limit:
                raise ValueError((key, j, error, limit))
            count += 1
if count != 119:
    raise ValueError(count)
print(count, "native scalar comparisons passed")

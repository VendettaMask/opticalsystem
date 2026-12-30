"""Validation only. Check raw Meep output against an independent .NET replay."""
import argparse
import csv
import math
from pathlib import Path

here = Path(__file__).resolve().parent
work = here.parents[3] / "artifacts" / "meep-media-replay"
args = argparse.ArgumentParser()
mode = args.add_mutually_exclusive_group()
mode.add_argument("--saved", action="store_true", help="read archived .NET output")
mode.add_argument("--archive", action="store_true", help="archive raw logs and fresh replay as CSV")
options = args.parse_args()
limits = {
    "steps": [0], "surface": [1e-12]*4, "density": [2e-10, 1e-6, 1e-6, 1e-12, 1e-12],
    "radiation": [1e-12]*12, "eps": [1e-12]*6, "energy": [1e-12]*3,
    "samples": [1e-12]*11, "frequency": [1e-7]*2,
    **{c: [1e-7]*6 for c in ("Ex","Ey","Ez","Hx","Hy","Hz")}
}
def parse(lines):
    values = {}
    for name, key, *row in csv.reader(lines):
        if (name,key) in values or len(row) != len(limits[key]):
            raise ValueError((name,key,row))
        values[name,key] = list(map(float,row))
    return values

raw = []
for log in sorted(here.glob("*.native.txt")):
    name = log.name.removesuffix(".native.txt")
    if name == "zero-current":  # J=0 is a separate rejection test.
        continue
    for line in log.read_text(encoding="utf-8-sig").splitlines():
        if line.partition(",")[0] in limits:
            raw.append(name + "," + line)
native = parse(raw)
lines = ((here if options.saved else work) / "managed.csv").read_text(encoding="utf-8-sig").splitlines()
managed = parse(lines)
if native.keys() != managed.keys() or sum(map(len,native.values())) != 442:
    raise ValueError((native.keys() ^ managed.keys(),sum(map(len,native.values()))))
if options.archive:
    for filename, rows in (("native.csv",raw), ("managed.csv",lines)):
        (here / filename).write_text("\n".join(rows)+"\n",encoding="ascii")
elif native != parse((here / "native.csv").read_text(encoding="ascii").splitlines()):
    raise ValueError("Native archive differs from raw logs")
failed = set()
total = 0
for (name,key), ref in native.items():
    errors = [abs(x-y) for x,y in zip(ref,managed[name,key],strict=True)]
    bad = sum(not math.isfinite(e) or e > limit for e,limit in zip(errors,limits[key],strict=True))
    total += bad
    if bad:
        failed.add(name)
    print(name,key,"%.5g" % max(errors),bad)
print(total,"scalar failures, failed cases:",sorted(failed))
raise SystemExit(int(bool(failed)))

"""Extract the two Meep grids. Based on ../micro-s4-forms/collect.py."""
import csv
import hashlib
import math
import re
import sys
from pathlib import Path

root = Path(sys.argv[1])
output = Path(sys.argv[2])

rows, inputs = [], []
for nm in (568, 573, 574):
    for d in (60, 120):
        for pol in "ps":
            path = root / f"d{d}" / f"{nm}-{d}-{pol}"
            info = path / "version.txt"
            version = (info if info.exists() else path.parent / "version.txt").read_text()
            if "Meep 1.25.0," not in version or "libctl 4.5.1" not in version:
                raise ValueError(path)
            ctl = (path / "model.ctl").read_bytes()
            if (f"(set! resolution {d})".encode() not in ctl or b"(set! Courant 0.4)" not in ctl
                    or b"(set! eps-averaging? true)" not in ctl):
                raise ValueError(path)
            steps = [int(t) for t in re.findall(rb"\(run-until (\d+)\)", ctl)]
            if steps[0] != 56 or sum(steps[1:]) != (340 if pol == "p" else 1020):
                raise ValueError(path)
            log = (path / "meep.log").read_text().splitlines()
            mpi = re.fullmatch(r"Using MPI version [\d.]+, (\d+) processes", log[0])
            if bool(mpi) != ("Using MPI version" in version):
                raise ValueError(f"Mismatch between executable and log: {path}")
            inputs.append((path.name, hashlib.sha256(ctl).hexdigest(), int(mpi[1]) if mpi else 1))
            if any("Padding " in line for line in log):
                raise ValueError(f"Meep changed the number of grid cells: {path}")
            checkpoints = [s for s in log if s.startswith("wave,")]
            if (path / "waves.csv").read_text().splitlines() != checkpoints:
                raise ValueError(path)
            times = [float(m[1]) for s in log if (m := re.match(r"run \d+ finished at t = (\S+) ", s))]
            if len(checkpoints) + 1 != len(steps) or len(times) != len(steps) or abs(times[0] - 56) > .41 / d:
                raise ValueError(path)
            for i, line in enumerate(checkpoints, 1):
                tag, wave, *data = line.split(",")
                values = list(map(float, data))
                t = sum(steps[1:i + 1])
                if (int(wave) != nm or len(values) != 4 or not all(map(math.isfinite, values))
                        or tag != "wave" or abs(times[i] - t) > .41 / d):
                    raise ValueError(line)
                rows.append((nm, d, pol, t, *data))

for file, labels, records in [
        ("meep.csv", "nm,d,pol,time,T,R,front,back", rows),
        ("controls.csv", "case,sha256,processes", inputs)]:
    with (output / file).open("w", newline="", encoding="ascii") as f:
        writer = csv.writer(f, lineterminator="\n")
        writer.writerow(labels.split(","))
        writer.writerows(records)

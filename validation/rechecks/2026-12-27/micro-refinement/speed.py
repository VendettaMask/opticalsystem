"""Compare the common prefix of serial and four-rank Meep log files."""
import csv
import re
import sys
from pathlib import Path


def read(path, ranks):
    log = (path / "meep.log").read_text()
    if ("Using MPI version" in log) != (ranks > 1) or (ranks > 1 and f", {ranks} processes" not in log):
        raise ValueError(path)
    records = [line.split(",")[1:] for line in log.splitlines() if line.startswith("wave,")]
    timing = {}
    # The last progress line in each segment is near its end and gives elapsed wall time.
    # Divide by completed steps only. Do not count initialization or extrapolate to t=1020.
    for match in re.finditer(r"Meep progress: ([\d.]+)/([\d.]+) = [\d.]+% done in ([\d.]+)s", log):
        elapsed, end, seconds = map(float, match.groups())
        timing[int(end)] = (round(300 * elapsed), seconds)
    return records, timing


def compare(serial, parallel, count):
    for nm in (568, 573, 574):
        name = f"{nm}-120-s"
        a, b = serial / name, parallel / name
        if (a / "model.ctl").read_bytes() != (b / "model.ctl").read_bytes():
            raise ValueError(name)
        old, old_t = read(a, 1)
        new, new_t = read(b, 4)
        if min(len(old), len(new)) < count:
            raise ValueError(f"Missing checkpoints in {name}")
        for i in range(count + 1):
            t = 170 * i if i else 56
            n1, s1 = old_t[t]
            n4, s4 = new_t[t]
            if min(n1, n4) < 0.95 * 300 * min(t, 170):
                raise ValueError((name, t, n1, n4))
            powers = ("", "", "", "")
            if i:
                v, w = old[i - 1], new[i - 1]
                if len(v) != 5 or len(w) != 5 or not (int(v[0]) == int(w[0]) == nm):
                    raise ValueError((v, w))
                delta = [abs(float(x) - float(y)) for x, y in zip(v[1:], w[1:], strict=True)]
                if not all(d < 1e-7 for d in delta):
                    raise ValueError((name, t, delta))
                powers = (v[1], v[2], 100 * delta[0], 100 * delta[1])
            yield nm, t, n1, s1, n4, s4, (s1 / n1) / (s4 / n4), *powers


if __name__ == "__main__":
    data = list(compare(Path(sys.argv[1]), Path(sys.argv[2]), 5))
    with (Path(sys.argv[3]) / "speed.csv").open("w", encoding="ascii", newline="") as f:
        writer = csv.writer(f, lineterminator="\n")
        writer.writerow("nm,end,serialSteps,serialSeconds,mpiSteps,mpiSeconds,speedup,serialT,serialR,deltaTPp,deltaRPp".split(","))
        writer.writerows(data)
    print("Max difference (pp)", max(max(row[-2:]) for row in data if row[1] != 56))
    for wave in (568, 573, 574):
        segments = [row for row in data if row[0] == wave]
        def total(col):
            return sum(row[col] for row in segments)
        print(wave, "speedup", (total(3) / total(2)) / (total(5) / total(4)))

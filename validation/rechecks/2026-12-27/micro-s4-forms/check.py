"""Recheck S4 parity and independent Meep fluxes using raw powers, in percentage points."""
import csv
import math
import sys
from itertools import product
from pathlib import Path

here = Path(__file__).resolve().parent
waves = (568, 573, 574)
forms = "Closed Normal Vector Jones Fft FftNormal FftVector FftJones".split()
forms += ["Subpixel", "Experimental"] + [s + "L" for s in forms]
channels = ("pT", "pR", "sT", "sR")


def read(file):
    with (here / (file + ".csv")).open(encoding="utf-8-sig", newline="") as f:
        return list(csv.DictReader(f))


def write(file, header, rows):
    with (here / (file + ".csv")).open("w", encoding="ascii", newline="") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(header.split(","))
        w.writerows(rows)


def require(test, case):
    if not test:
        raise ValueError(case)


def maximum(a, b):
    return max(abs(x - y) for x, y in zip(a, b, strict=True)) * 100


def spread(values):
    return max((max(col) - min(col)) * 100 for col in zip(*values, strict=True))


def passive(p):
    return min(p) >= -1e-10 and max(p[0] + p[1], p[2] + p[3]) <= 1 + 1e-7


def index(rows, key, columns):
    out = {}
    for row in rows:
        k = key(row)
        powers = tuple(float(row[f]) for f in columns)
        require(k not in out and all(map(math.isfinite, powers)), row)
        if "passive" in row:
            require(row["passive"] == str(passive(powers)), row)
        out[k] = powers
    return out


def s4(file, orders, selected, layers=False):
    cols = ("T", "R") if layers else channels
    if layers:
        def key(r):
            return r["form"], r["cell"], r["pol"], int(r["m"]), int(r["n"])
        expected = {(f, cell, pol, m, n) for f, cell, pol, m in product(selected, ("ridge", "posts"), "ps", (-1, 0))
                    for n in ((0,) if cell == "ridge" else (-1, 0))}
    else:
        def key(r):
            return r["form"], int(r["order"]), int(r["nm"])
        expected = set(product(selected, orders, waves))
    managed = index(read(file + "-managed"), key, cols)
    native = index(read(file + "-native"), key, cols)
    require(managed.keys() == expected == native.keys(), (file, len(managed), len(native)))
    largest = 0
    for form in selected:
        delta = [maximum(v, native[k]) for k, v in managed.items() if k[0] == form]
        largest = max(largest, max(delta))
        parity.append((file, form, len(cols) * len(delta), max(delta)))
    print(f"{file}: {len(cols) * len(expected)} powers, max difference {largest:.6g} pp")
    require(largest < 1e-5, (file, largest))
    return managed


parity = []
s4("low", (3,), forms)
s4("circular", (3,), forms)
s4("layers", (), forms, True)
grid = s4("band", (5, 7, 9), forms)
if "--band-only" not in sys.argv:
    grid.update(s4("high", (11, 13, 15), ["Closed"]))
write("parity", "suite,form,readings,maxPp", parity)
rows = []
for form, nm in product(forms, waves):
    levels = [grid[form, order, nm] for order in (5, 7, 9)]
    control = grid["Closed", 9, nm]
    valid = all(map(passive, [*levels, control]))
    change = spread(levels)
    cross = maximum(levels[-1], control)
    rows.append((nm, form, valid, change, cross, valid and max(change, cross) <= 1))
write("convergence", "nm,form,passive,ordersPp,vsClosedPp,stable", rows)
print("Passing S4 5/7/9 rows:", sum(r[-1] for r in rows), "/", len(rows))
if "--band-only" in sys.argv or "--s4-only" in sys.argv:
    sys.exit(0)


def meep_key(r):
    return int(r["nm"]), int(r["d"]), r["pol"], int(r["time"])


meep = index(read("meep"), meep_key, ("T", "R", "front", "back"))
expected = {(nm, d, pol, t) for nm, d, pol in product(waves, (50, 100), "ps")
            for t in range(170, (340 if pol == "p" else 1020) + 1, 170 if d == 50 else 85)}
require(meep.keys() == expected, meep.keys() ^ expected)
windows, comparison = [], []
for nm in waves:
    good, powers = True, {}
    for d in (50, 100):
        def both(offset):
            return meep[nm, d, "p", 340 - offset][:2] + meep[nm, d, "s", 1020 - offset][:2]

        p = powers[d] = both(0)
        check_air = all(a < 0 and b < 0 and abs(a / b - 1) < .02
                        for (w, res, _, _), (_, _, a, b) in meep.items() if (w, res) == (nm, d))
        balance = 100 * max(abs(p[0] + p[1] - 1), abs(p[2] + p[3] - 1))
        delta = maximum(p, both(170))
        ok = check_air and min(p) >= 0 and max(balance, delta) <= 1
        good &= ok
        windows.append((nm, d, *p, check_air, balance, delta, ok))
    sensitivity = maximum(powers[50], powers[100])
    fine = powers[100]
    good &= sensitivity <= 1
    for form, top in [(f, 9) for f in forms] + [("Closed", 13), ("Closed", 15)]:
        levels = [grid[form, i, nm] for i in (top - 4, top - 2, top)]
        q = levels[-1]
        control = grid["Closed", top, nm]
        s4_ok = all(map(passive, [*levels, control])) and max(spread(levels), maximum(q, control)) <= 1
        errors = [100 * abs(a - b) for a, b in zip(q, fine, strict=True)]
        comparison.append((nm, form, top, 50 * (q[0] + q[2]), 50 * (fine[0] + fine[2]),
                           50 * abs(q[0] + q[2] - fine[0] - fine[2]), *errors, max(errors),
                           maximum(q, powers[50]), sensitivity, spread(levels), maximum(q, control),
                           s4_ok, good, s4_ok and good and max(errors) <= 1))
        if form == "Closed":
            print(f"{nm} M{top} T {comparison[-1][3]:.6f}% / {comparison[-1][4]:.6f}% "
                  f"max {max(errors):.6f} pp, mesh {sensitivity:.6f} pp")
write("windows", "nm,d,pT,pR,sT,sR,airValid,balancePp,last170Pp,stable", windows)
write("comparison", "nm,form,order,rcwaTPercent,meepTPercent,avgTPp,pTPp,pRPp,sTPp,sRPp,maxPp,"
      "vsCoarsePp,meshPp,ordersPp,vsClosedPp,s4Stable,meepStable,passed", comparison)
print("Passing cross-check rows:", sum(r[-1] for r in comparison), "/", len(comparison))

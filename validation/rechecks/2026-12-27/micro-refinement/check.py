"""Check all three wavelengths together. Values in input CSVs are linear powers."""
import csv
import itertools
import math
import sys
from pathlib import Path

root = Path(__file__).resolve().parent
baseline = root.parent / 'micro-s4-forms'
waves = (568, 573, 574)
cols = ('pT', 'pR', 'sT', 'sR')


def require(ok, context):
    if not ok:
        raise ValueError(context)


def read(name, path=root):
    with (path / f'{name}.csv').open(encoding='utf-8-sig', newline='') as file:
        return list(csv.DictReader(file))


def write(name, fields, data):
    with (root / f'{name}.csv').open('w', encoding='ascii', newline='') as file:
        writer = csv.writer(file, lineterminator='\n')
        writer.writerow(fields.split(','))
        writer.writerows(data)


def delta(a, b):
    return [100 * abs(x - y) for x, y in zip(a, b, strict=True)]


def spread(levels):
    return [100 * (max(c) - min(c)) for c in zip(*levels, strict=True)]


def average_t(v):
    return 50 * (v[0] + v[2])


def powers(row, fields):
    v = tuple(float(row[k]) for k in fields)
    require(all(math.isfinite(x) for x in v), row)
    return v


def s4_valid(v):
    return min(v) >= 0 and max(v[0] + v[1], v[2] + v[3]) <= 1.0000001


def s4(name):
    entries = {}
    for r in read(name):
        k = int(r['order']), int(r['nm'])
        require(k not in entries and r.get('form', 'Closed') == 'Closed', r)
        entries[k] = powers(r, cols)
        if 'passive' in r:
            require(str(s4_valid(entries[k])) == r['passive'], r)
    return entries


m = s4('managed')
s = s4('native')
highest = max(order for order, nm in m)
require(highest in (21, 23, 25), highest)
orders = range(17, highest + 1, 2)
required = set(itertools.product(orders, waves))
require(m.keys() == required == s.keys(), (required ^ m.keys(), required ^ s.keys()))
parity, convergence = [], []
for key in sorted(required):
    errors = delta(m[key], s[key])
    require(max(errors) < 1e-5 and s4_valid(m[key]) == s4_valid(s[key]), (key, errors))
    parity.append((*key, *errors, max(errors)))
for r in read('high-managed', baseline):
    if r['form'] == 'Closed' and r['order'] == '15':
        m[15, int(r['nm'])] = powers(r, cols)
for nm in waves:
    for order in range(19, highest + 1, 2):
        levels = [m[i, nm] for i in (order-4, order-2, order)]
        diffs = spread(levels)
        valid = all(map(s4_valid, levels))
        convergence.append((nm, order, *diffs, max(diffs), valid, valid and max(diffs) <= 1))
write('parity', 'order,nm,pTPp,pRPp,sTPp,sRPp,maxPp', parity)
write('orders', 'nm,highest,pTPp,pRPp,sTPp,sRPp,maxPp,powerValid,stable', convergence)
print('S4', 4 * len(required), 'powers. Largest difference (pp)', max(v[-1] for v in parity))
for c in convergence:
    print('Order spread', c[0], c[1], c[6], 'pp', c[-1])
if '--s4-only' in sys.argv:
    sys.exit(0)

meep = {}
for r in read('meep'):
    key = int(r['nm']), int(r['d']), r['pol'], int(r['time'])
    require(key not in meep, r)
    meep[key] = powers(r, ('T', 'R', 'front', 'back'))
expected = {(nm, d, pol, t) for nm, d, pol in itertools.product(waves, (60, 120), 'ps')
            for t in range(170, (340 if pol == 'p' else 1020) + 1, 170)}
require(meep.keys() == expected, meep.keys() ^ expected)
reference = {int(r['nm']): powers(r, cols) for r in read('windows', baseline) if r['d'] == '100'}
windows, grids, checks = [], [], []
for nm in waves:
    by_grid = {}
    all_ok = True
    for d in (60, 120):
        def sample(lag):
            return meep[nm, d, 'p', 340-lag][:2] + meep[nm, d, 's', 1020-lag][:2]
        v = by_grid[d] = sample(0)
        air = all(a < 0 and b < 0 and abs(a/b-1) < .02
                  for (w, res, _, _), (_, _, a, b) in meep.items() if (w, res) == (nm, d))
        balance = 100 * max(abs(v[0]+v[1]-1), abs(v[2]+v[3]-1))
        change = delta(v, sample(170))
        stable = air and min(v) >= 0 and max(balance, *change) <= 1
        all_ok &= stable
        windows.append((nm, d, *v, air, balance, max(change[:2]), max(change[2:]), stable))
    f = by_grid[120]
    grid = delta(by_grid[60], f)
    adjacent = delta(reference[nm], f)
    mesh_ok = all_ok and max(grid) <= 1
    grids.append((nm, *grid, max(grid), *adjacent, max(adjacent), mesh_ok))
    for w, order, *metrics in convergence:
        if w != nm:
            continue
        v = m[order, nm]
        err = delta(v, f)
        match = max(err) <= 1
        checks.append((nm, order, average_t(v), average_t(f), abs(average_t(v)-average_t(f)),
                       *err, max(err), metrics[4], max(grid), max(adjacent), match, metrics[-1],
                       mesh_ok, match and metrics[-1] and mesh_ok))
        if order == highest:
            print(nm, 'max difference', max(err), 'pp, grid', max(grid), 'pp. Pass', checks[-1][-1])
write('windows', 'nm,d,pT,pR,sT,sR,airValid,balancePp,lastPpp,lastSpp,stable', windows)
write('grids', 'nm,pTPp,pRPp,sTPp,sRPp,maxPp,adjPTPp,adjPRPp,adjSTPp,adjSRPp,adjMaxPp,stable', grids)
write('comparison', 'nm,highest,rcwaTPercent,meepTPercent,avgTPp,pTPp,pRPp,sTPp,sRPp,maxPp,'
      'ordersPp,gridPp,adjacentPp,withinOnePp,ordersStable,gridStable,passed', checks)

# The last two orders are independent original S4 runs, with no product parity claim.
extra = s4('native-extra')
require(extra.keys() == set(itertools.product((23, 25), waves)), extra.keys())
native = s | extra
higher = []
for nm in waves:
    f = meep[nm, 120, 'p', 340][:2] + meep[nm, 120, 's', 1020][:2]
    for order in (23, 25):
        levels = [native[i, nm] for i in (order-4, order-2, order)]
        drifts = spread(levels)
        valid = all(map(s4_valid, levels))
        errors = delta(levels[-1], f)
        higher.append((nm, order, *drifts, max(drifts), valid, valid and max(drifts) <= 1,
                       *errors, max(errors)))
        print('Original S4', nm, order, 'spread', max(drifts), 'pp, Meep difference', max(errors), 'pp')
write('higher', 'nm,highest,orderPTPp,orderPRPp,orderSTPp,orderSRPp,ordersPp,powerValid,'
      'ordersStable,pTPp,pRPp,sTPp,sRPp,maxPp', higher)

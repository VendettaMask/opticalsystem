"""Extract controls 07 and compare raw data for both polarizations, including failed windows."""
import csv
import math
import re
import sys
from collections import Counter
from pathlib import Path

here = Path(__file__).resolve().parent
names = ['air_front', 'air_back', 'T', 'R']
fields = [f'{point}_{c}' for point in ('front', 'plate') for c in ('Ex', 'Ey', 'Ez', 'Hx', 'Hy', 'Hz')]
data = names + [f'{field}_{part}' for field in fields for part in ('Re', 'Im')]
keys = [(nm, pol) for nm in range(450, 751) for pol in 'ps']


def write(name, header, rows):
    with (here / name).open('w', encoding='ascii', newline='') as f:
        out = csv.writer(f, lineterminator='\n')
        out.writerow(header)
        out.writerows(rows)


def extract(root):
    version = (root / 'version.txt').read_text()
    if 'Meep 1.25.0,' not in version or 'libctl 4.5.1' not in version:
        raise ValueError(version)
    for nm, pol in keys:
        log = (root / f'{nm}-{pol}.log').read_text()
        counts = re.findall(r'run \d+ finished at t = \S+ \((\d+) timesteps\)', log)
        if counts != ['14847', '13994'] or 'Padding ' in log or 'Elapsed run time' not in log:
            raise ValueError((nm, pol, counts))
        power, = [line.split(',')[1:] for line in log.splitlines() if line.startswith('grazing,')]
        p, q = [line.split(',')[1:] for line in log.splitlines() if line.startswith('point,')]
        if (power[0], len(power), float(p[0]), len(p), float(q[0]), len(q)) != (str(nm), 5, .535, 13, -.47, 13):
            raise ValueError((nm, pol))
        yield [nm, pol, *counts, *power[1:], *p[1:], *q[1:]]


def read(path):
    with path.open(encoding='utf-8-sig', newline='') as file:
        rows = list(csv.DictReader(file))
    if [(int(r['nm']), r['pol']) for r in rows] != keys:
        raise ValueError(f'Incomplete spectrum: {path}')
    for row in rows:
        if (row['air_steps'], row['steps']) != ('14847', '13994') or not all(math.isfinite(float(row[k])) for k in data):
            raise ValueError(row)
    return rows


native = 'grazing-native.csv'
if len(sys.argv) > 2:
    write(native, ['nm', 'pol', 'air_steps', 'steps', *data], list(extract(Path(sys.argv[2]))))
rows = []
for a, b in zip(read(here / native), read(Path(sys.argv[1])), strict=True):
    diff = {k: float(b[k]) - float(a[k]) for k in data}
    if b['stable'] not in ('False', 'True'):
        raise ValueError(b)
    rows.append([a['nm'], a['pol'], b['stable'], b['issues'], *[abs(diff[k]) for k in names],
                 *[math.hypot(diff[f + '_Re'], diff[f + '_Im']) for f in fields]])
write('grazing-errors.csv', ['nm', 'pol', 'stable', 'issues'] + ['err_' + f for f in names + fields], rows)
print('Checks', Counter((row[2], row[3]) for row in rows))
for j, name in enumerate(names + fields, 4):
    worst = max(rows, key=lambda row: row[j])
    print(name, worst[j], *worst[:2])

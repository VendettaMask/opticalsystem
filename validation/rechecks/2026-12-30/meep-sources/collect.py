"""Extract the unmodified Meep 1.25.0 runs. Products never load these tables."""
from pathlib import Path
import gzip
import hashlib
import re
import sys

here = Path(__file__).resolve().parent
logs = Path(sys.argv[1])
version = (logs / 'version.txt').read_text()
if 'Meep 1.25.0,' not in version or 'libctl 4.5.1' not in version:
    raise ValueError(version)


def extract(case, tag, count):
    lines = (logs / (case + '.log')).read_text().splitlines()
    if any('Padding ' in x for x in lines) or not any('Elapsed run time' in x for x in lines):
        raise ValueError(case)
    rows = [x[len(tag)+1:] for x in lines if x.startswith(tag + ',')]
    if len(rows) != count:
        raise ValueError((case, tag, count, len(rows)))
    return rows


def write(name, rows):
    path = here / name
    content = ('\n'.join(rows) + '\n').encode('ascii')
    if not path.exists() or path.read_bytes().replace(b'\r\n', b'\n') != content:
        path.write_bytes(content)


cases = ['air', 'array', 'grid']
points = ['model,step,x_um,y_um,z_um,Ex,Ey,Ez,Hx,Hy,Hz']
phasors = ['model,step,re,im']
for name in cases:
    points += [name + ',' + row for row in extract(name, 'probe', 44)]
    phasors += [name + ',' + row for row in extract(name, 'phasor', 1)]
write('probes.csv', points)
write('phasors.csv', phasors)
files = [case + '.ctl' for case in cases] + ['probes.csv', 'phasors.csv']
plate = ['nm,pol,air_steps,steps,air_front,air_back,T,R']
for nm in (450, 600, 750):
    for pol in ('p', 's'):
        case = f'long-{nm}-{pol}'
        counts = re.findall(r'run \d+ finished at t = \S+ \((\d+) timesteps\)', (logs / (case + '.log')).read_text())
        wavelength, *data = extract(case, 'pulse', 1)[0].split(',')
        if counts != ['82659', '82659'] or len(data) != 4 or int(wavelength) != nm:
            raise ValueError(case)
        plate.append(','.join([wavelength, pol, *counts, *data]))
write('long.csv', plate)
files.append('long.csv')
steps = int(re.findall(r'run \d+ finished at t = \S+ \((\d+) timesteps\)',
                       (logs / 'pillar.log').read_text())[-1])
if steps != 40696:
    raise ValueError(f'Unexpected pillar duration: {steps}')
field = extract('pillar', 'field', steps + 1)
if any(int(row.split(',')[0]) != i for i, row in enumerate(field)):
    raise ValueError('Incomplete trace')
trace = ('step,Ex,Hy\n' + '\n'.join(field) + '\n').encode('ascii')
(here / 'trace.csv.gz').write_bytes(gzip.compress(trace, mtime=0))
write('dft.csv', ['nm,ExRe,ExIm,HyRe,HyIm'] + extract('pillar', 'dft', 7))
write('power.csv', ['nm,T,R'] + extract('pillar', 'wave', 7))
files += ['pillar.ctl', 'trace.csv.gz', 'dft.csv', 'power.csv']


def digest(name):
    data = (here / name).read_bytes()
    if not name.endswith('.gz'):
        data = data.replace(b'\r\n', b'\n')
    return hashlib.sha256(data).hexdigest()


write('inputs.sha256', [digest(name) + '  ' + name for name in files])

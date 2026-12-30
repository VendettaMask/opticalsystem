"""Compare raw Meep 1.25.0 records with separately computed product results."""
import argparse
import csv
import gzip
import math
import re
from pathlib import Path

here = Path(__file__).resolve().parent
parts = ['Ex', 'Ey', 'Ez', 'Hx', 'Hy', 'Hz']
points = [(40, 20, 300), (-30, 50, 120), (70, -35, 480), (0, 0, 300)]
args = argparse.ArgumentParser()
args.add_argument('case', choices=['device', 'refine', 'probes', 'long'])
args.add_argument('product', type=Path)
args.add_argument('--logs', type=Path, help='Extract original Meep logs before comparing.')
options = args.parse_args()


def checked(condition, message):
    if not condition:
        raise ValueError(message)


def read(path):
    with path.open(encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))


def write(file, header, rows):
    with (here / file).open('w', encoding='ascii', newline='') as f:
        out = csv.writer(f, lineterminator='\n')
        out.writerow(header.split(','))
        out.writerows(rows)


def records(name, counts):
    log = (options.logs / (name + '.log')).read_text()
    # C++ status lines can interrupt Guile's buffered writes, including
    # inside a number. mympi.cpp::initialize::~initialize also prints a
    # leading newline. Require and remove exactly one complete footer.
    log = re.sub(r'on time step \d+ \(time=[\d.eE+-]+\), [\d.eE+-]+ s/step\n', '', log)
    log, footers = re.subn(r'\nElapsed run time = [\d.eE+-]+ s\n', '', log)
    actual = re.findall(r'run \d+ finished at t = \S+ \((\d+) timesteps\)', log)
    checked([int(n) for n in actual] == counts and 'Padding ' not in log and footers == 1, name)
    return log.splitlines()


def select(lines, prefix, count):
    rows = [line.split(',')[1:] for line in lines if line.startswith(prefix + ',')]
    checked(len(rows) == count, prefix)
    return rows


def number(s):
    v = float(s)
    checked(math.isfinite(v), s)
    return v


def diff(a, b):
    return abs(number(a) - number(b))


def device():
    ids = [(0, 50, 3973), (1, 50, 4048), (2, 50, 3973), (0, 100, 7945)]
    if options.logs:
        samples, dfts = [], []
        for model, res, n in ids:
            lines = records(f'{model}-{res}', [n])
            for j, row in enumerate(select(lines, 'probe', 100)):
                checked(int(row[0]) == [60, 140, 220, 450][j // 25] and len(row) == 7, row)
                samples.append([model, res, row[0], j % 25, *row[1:]])
            for j, row in enumerate(select(lines, 'phasor', 25)):
                checked(int(row[0]) == n and len(row) == 6, row)
                dfts.append([model, res, n, j, *row[1:]])
        write('device-samples.csv', 'model,res,step,index,Ex,Ey,Ez,Hx,Hy,Hz', samples)
        write('device-native.csv', 'model,res,step,index,x_um,y_um,z_um,re,im', dfts)
    native = read(here / 'device-samples.csv')
    product = read(options.product)
    checked(len(native) == len(product) == 400, 'device samples')
    checks = []
    fields = read(here / 'device-native.csv')
    for model, res, n in ids:
        def matches(r):
            return int(r['model']) == model and int(r['res']) == res

        errors = []
        for a, b in zip(native, product, strict=True):
            checked(all(a[k] == b[k] for k in ['model', 'res', 'step', 'index']), (a, b))
            if matches(a):
                errors.extend(diff(a[c], b[c]) for c in parts)
        checked(len(errors) == 600, 'component count')
        file = 'pair' if res == 100 else f'{model}-{res}'
        results = read(here.parents[3] / 'artifacts/meep-device' / (file + '.csv'))
        checked(len(results) == 25, file)
        complex_errors = []
        for a, b in zip(filter(matches, fields), results, strict=True):
            checked(int(b['step']) == n, b)
            for c in 'xyz':
                checked(diff(1000 * number(a[c + '_um']), b[c + '_nm']) < 1e-12, b)
            value = complex(number(b['raw_dft_real']), number(b['raw_dft_imag']))
            complex_errors.append(abs(value - complex(number(a['re']), number(a['im']))))
            if res == 100:
                checked(b['field_mesh_passed'] == 'False', 'coarse pair must stay unresolved')
        checks.append([model, res, n, len(errors), max(errors), len(complex_errors), max(complex_errors)])
        print(checks[-1])
        checked(max(errors) <= 2e-12 and max(complex_errors) <= 1e-13, file)
    write('device-comparison.csv', 'model,res,steps,values,max_error,complex_values,max_complex_error', checks)


def refine():
    # On the 10 -> 5 nm pair both runs use the coarse plane's 7 by 9 lattice.
    planes = (9, -55)
    if options.logs:
        raw = []
        for res, steps in [(100, 7945), (200, 15890)]:
            lines = records(f'dense-{res}', [steps])
            for j, row in enumerate(select(lines, 'phasor', 126)):
                checked(len(row) == 6 and int(row[0]) == steps, row)
                raw.append([planes[j // 63], j % 63, res, *row])
        write('dense-native.csv', 'z_nm,index,res,steps,x_um,y_um,z_um,re,im', raw)
    native = read(here / 'dense-native.csv')
    checked(len(native) == 252, 'expected two pairs of 63 points')
    report = []
    for z, summary in zip(planes, read(options.product), strict=True):
        checked(summary['z_nm'] == str(z) and summary['points'] == '63', summary)
        fields = read(here.parents[3] / 'artifacts/meep-device' / f'dense-{z}.csv')
        checked(len(fields) == 63, z)
        errors, pair = [], []
        for res, key, prefix in [(100, 'coarse_steps', 'coarse'), (200, 'fine_steps', 'raw_dft')]:
            rows = [a for a in native if int(a['z_nm']) == z and int(a['res']) == res]
            values = []
            for j, (a, b) in enumerate(zip(rows, fields, strict=True)):
                checked(int(a['index']) == j and a['steps'] == summary[key] and
                        b['step'] == summary['fine_steps'] and b['field_mesh_passed'] == summary['passed'], a)
                for c in 'xyz':
                    checked(diff(1000 * number(a[c + '_um']), b[c + '_nm']) < 1e-12, b)
                ref = complex(number(a['re']), number(a['im']))
                prod = complex(number(b[prefix + '_real']), number(b[prefix + '_imag']))
                values.append(ref)
                errors.append(abs(ref - prod))
            pair.append(values)
        delta = max(abs(a-b) for a, b in zip(*pair, strict=True))
        scale = max(abs(v) for vector in pair for v in vector)
        verdict = delta <= .01 * scale
        checked(max(errors) <= 1e-13 and diff(summary['difference'], delta) < 1e-13 and
                diff(summary['relative'], delta / scale) < 1e-10 and summary['passed'] == str(verdict), z)
        report.append([z, len(errors), max(errors), delta, delta / scale, summary['relative'], verdict])
        print(report[-1])
    write('dense-comparison.csv', 'z_nm,values,max_error,meep_difference,meep_relative,product_relative,passed', report)


def probes():
    if options.logs:
        lines = records('probes', [2970, 40696])
        values = select(lines, 'field', 40697)
        for i, row in enumerate(values):
            checked(len(row) == 25 and int(row[0]) == i, ('probe step', i, row))
        raw = ''.join(','.join(v) + '\n' for v in values).encode('ascii')
        (here / 'probes.csv.gz').write_bytes(gzip.compress(raw, mtime=0))
        write('probes-dft.csv', 'id,nm,re,im', select(lines, 'dft', 168))
    worst = [0.] * 24
    product = here.parents[3] / 'artifacts/meep-probes/product.csv.gz'
    with gzip.open(here / 'probes.csv.gz', 'rt') as a, gzip.open(product, 'rt') as b:
        for i, (u, v) in enumerate(zip(csv.reader(a), csv.reader(b), strict=True)):
            checked(len(u) == len(v) == 25 and u[0] == v[0] == str(i), i)
            for j in range(24):
                worst[j] = max(worst[j], diff(u[j+1], v[j+1]))
    checked(i == 40696, i)
    results = []
    for a, b in zip(read(here / 'probes-dft.csv'), read(options.product), strict=True):
        j, nm = divmod(len(results), 7)
        checked(a['id'] == b['id'] == str(j) and a['nm'] == b['nm'] == str(450+nm*50), a)
        val = complex(number(b['re']), number(b['im']))
        ref = complex(number(a['re']), number(a['im']))
        results.append([*points[j//6], parts[j%6], a['nm'], i+1, worst[j], a['re'], a['im'], b['re'], b['im'], abs(val-ref)])
    checked(len(results) == 168, 'missing DFT')
    write('probes-comparison.csv', 'x_nm,y_nm,z_nm,component,nm,count,max_trace_error,meep_re,meep_im,product_re,product_im,abs_error', results)
    peak = max(r[-1] for r in results)
    print('samples', (i+1)*24, 'max error', max(worst), 'max DFT error', peak)
    checked(max(worst) <= 2e-12 and peak <= 1e-13, 'probe mismatch')


def band():
    keys = [(nm, pol) for nm in range(450, 751) for pol in 'ps']
    if options.logs:
        ver = (options.logs / 'version.txt').read_text()
        checked('Meep 1.25.0,' in ver and 'libctl 4.5.1' in ver, ver)
        raw = []
        for nm, pol in keys:
            lines = records(f'{nm}-{pol}', [82659, 82659])
            values, = select(lines, 'pulse', 1)
            checked(int(values[0]) == nm and len(values) == 5, values)
            raw.append([nm, pol, 82659, 82659, *values[1:]])
        write('long-native.csv', 'nm,pol,air_steps,steps,air_front,air_back,T,R', raw)
    results = []
    for key, a, b in zip(keys, read(here / 'long-native.csv'), read(options.product), strict=True):
        checked((int(a['nm']), a['pol']) == key == (int(b['nm']), b['pol']), key)
        checked(all(a[k] == b[k] == '82659' for k in ('air_steps', 'steps')), key)
        results.append([*key, b['stable'], b['issues'], b['T'], b['R'], diff(a['T'], b['T']), diff(a['R'], b['R'])])
    write('long-comparison.csv', 'nm,pol,stable,issues,T,R,err_T,err_R', results)
    print('stable', sum(row[2] == 'True' for row in results), 'of', len(results))
    for j in (6, 7):
        print('TR'[j-6], max(results, key=lambda row: row[j]))
    checked(all(row[2] == 'True' and row[3] == 'None' and round(row[6], 11) == round(row[7], 11) == 0
                for row in results), 'long pulse mismatch or instability')


{'device': device, 'refine': refine, 'probes': probes, 'long': band}[options.case]()

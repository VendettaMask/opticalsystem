"""Reconcile the two fixed matrices. Recheck FFT outputs on their full physical domain."""
import csv
import hashlib
import json
import zipfile
from collections import Counter
from pathlib import Path

import numpy as np

out = Path(__file__).resolve().parent
root = out.parents[3]
dec = out.parents[1] / '2026-12-12/accuracy/study-95'
nov = out.parents[1] / '2026-11-08'
work = root / 'artifacts/validation/accuracy-20261212/study'


def load(p):
    return json.loads(p.read_bytes())


def readcsv(p):
    with p.open(encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))


def writecsv(name, values):
    with (out / name).open('w', encoding='utf-8-sig', newline='') as f:
        writer = csv.DictWriter(f, fieldnames=values[0].keys(), lineterminator='\n')
        writer.writeheader()
        writer.writerows(values)


def sha(data):
    return hashlib.sha256(data).hexdigest()


def native(record, points, curve):
    archive = nov.parent / '2026-11-07' / record['archive']
    if archive not in verified:
        assert sha(archive.read_bytes()) == record['archiveSha256']
        verified.add(archive)
    with zipfile.ZipFile(archive) as z:
        b = z.read(record['dataMember'])
        assert sha(b) == record['dataSha256']
        assert sha(z.read(record['settingsMember'])) == record['readbackSha256']
        assert record['selectorsAndOtherPropertiesMatch']
        if curve:
            b = z.read(record['dataMember'].replace('data.json', 'data.txt'))
            assert sha(b) == record['textSha256']
            entries = [line.split() for line in b.decode('utf-16').splitlines()]
            entries = [e for e in entries if len(e) == 3 and e[0].isdigit()]
            src = np.array(entries, dtype=float)
            assert np.all(np.diff(src[:, 1]) > 0)
            axis = [p['x'] for p in points]
            assert min(axis) >= src[0, 1] and max(axis) <= src[-1, 1]
            return np.interp(axis, src[:, 1], src[:, 2])
        grid, = json.loads(b)['dataGrids']
        xx = grid['minX'] + grid['dx'] * np.arange(grid['nx'])
        yy = grid['minY'] + grid['dy'] * np.arange(grid['ny'])
        assert np.array_equal(np.tile(xx, len(yy)), [p['x'] for p in points])
        assert np.array_equal(np.repeat(yy, len(xx)), [p['y'] for p in points])
        return np.array(grid['values']).ravel()


def metric(a, b, t):
    assert a.shape == b.shape and np.all(np.isfinite(a)) and np.all(np.isfinite(b))
    delta = np.abs(a - b)
    nrmse = np.sqrt(np.mean(delta**2)) / max(t['absolute'], np.max(np.abs(b)))
    count = np.sum(delta > t['absolute'] + t['relative'] * np.abs(b))
    return nrmse, count, np.max(delta)


def fft_results():
    checks = []
    for group in ('fft-low-reference-disposition', 'fft-low-close-disposition'):
        manifest = load(nov / group / 'three-way-comparison.json')
        assert manifest['policySha256'] == load(dec / 'interim-identity.json')['policySha256']
        for record in manifest['rows']:
            if record['key'] == 'MTF':
                continue
            i = record['index']
            data = work / 'analyses' / f'{i:04}' / 'data.json'
            receipt = load(data.with_name('execution.json'))
            assert receipt['coreSha256'] == load(dec / 'interim-identity.json')['coreSha256']
            assert receipt['index'] == i
            req = requests[i - 1]
            spec = jobs[i - 1]
            lens = models[spec['lensIndex'] - 1]
            assert req['key'] == spec['key'] == record['key']
            assert str(spec['configuration']) == req['configuration']
            assert req['lens'] == spec['lens'] == lens['lens']
            assert all(n['sourceSha256'] == lens['sourceSha256'] for n in record['native'])
            assert sha((root / 'src/OpticalSystemDesign.App/Assets/SequentialExamples' / req['lens']).read_bytes()) == lens['sourceSha256']
            t = spec['settings']['quantities']['Irradiance']
            current = load(data)
            assert current['outcome'] == 'Success'
            series, = current['plotSeries']
            curve = req['key'] == 'FFT PSF Cross Section'
            points = series['points']
            assert len(points) == (201 if curve else 16384)
            values = np.array([p['y' if curve else 'value'] for p in points])
            low, high = [native(n, points, curve) for n in record['native']]
            convergence = metric(low, high, t)[0]
            coarse = metric(values, low, t)[0]
            fine, point_failures, worst = metric(values, high, t)
            checks.append(dict(index=i, lens=req['lens'], configuration=req['configuration'], key=req['key'],
                direct=req['conclusion'], samples=len(values), nativeLow=record['native'][0]['sampling'],
                nativeHigh=record['native'][1]['sampling'], product=current['values']['PupilSampling'],
                nrmseLimit=t['nrmse'], nativeToNative=convergence, productToLow=coarse, productToHigh=fine,
                maxAbsToHigh=worst, individualValuesAboveTolerance=point_failures,
                allThreeNrmseWithinLimit=max(convergence, coarse, fine) <= t['nrmse'], dataSha256=sha(data.read_bytes())))
    assert len(checks) == 11
    writecsv('fft.csv', sorted(checks, key=lambda x: x['index']))


def reconcile():
    evidence = {}
    for group in ('differences', 'close', 'incomparable'):
        for rec in readcsv(nov / ('menu-frozen-' + group + '-disposition/by-request.csv')):
            evidence[rec['index']] = rec.get('referenceContract') or rec['referenceFamily']
    controls = {r['index'] for r in readcsv(out / 'fft.csv')}
    changes = Counter()
    review = []
    for original, req in zip(old, requests, strict=True):
        assert all(original[k] == req[k] for k in ('index', 'lens', 'configuration'))
        assert original['analysis'] == req['key']
        i = req['index']
        prev = original['currentFixedVsFrozenReference']
        now = req['conclusion']
        changes[(prev, now)] += 1
        if now == 'Pass' and prev == 'Pass':
            continue
        contrast = 'DifferentVerdict' if prev != now else 'SameVerdict'
        if i in controls:
            contrast = 'HighSamplingCrossCheck'
        elif now == 'Error':
            contrast = 'Explicit64PhaseGate'
        elif now == 'Difference' and prev == 'Pass':
            contrast = 'DirectRegression'
        review.append(dict(index=i, lens=original['lens'], configuration=req['configuration'], key=req['key'],
            directNov=prev, directDec=now, change=contrast, historicalControl=evidence.get(i, original['acceptanceEvidence']),
            historicalStatus=original['acceptedStatus']))
    print(changes)
    writecsv('review.csv', review)
    lenses = []
    for item in load(dec / 'lens-results.json'):
        rows = [r for r in review if r['lens'] == item['lens']]
        lenses.append(dict(index=item['index'], lens=item['lens'], configurations=item['configurations'],
            total=item['total'], **{k:item['counts'].get(k, 0) for k in ('Pass','Close','Difference','Error','Incomparable')},
            changed=' '.join(r['index'] for r in rows if r['directNov'] != r['directDec']),
            nonpassingNumerical=' '.join(r['index'] for r in rows if r['directDec'] in ('Difference','Close','Error'))))
    assert len(lenses) == 95
    writecsv('lenses.csv', lenses)


def frozen_changes():
    def data_vector(d, key):
        if key == 'First Order':
            return np.array([d['values'][x] for x in ('EffectiveFocalLength', 'FNumber')],float), 'EFL_mm,FNumber'
        if key == 'Single Ray Trace':
            return np.asarray(d['values']['RealRayData'],float), 'RealRayData'
        channels = ('xQuantity','xUnit','yQuantity','yUnit','valueQuantity','valueUnit')
        identity = [[series.get(k) for k in channels] for series in d['plotSeries']]
        values = np.array([[p['x'],p['y'],p['value'] if p['value'] is not None else np.nan]
                            for series in d['plotSeries'] for p in series['points']],float)
        assert values.size > 0
        return values, json.dumps(identity,separators=(',',':'))

    changes = []
    for group in ('close','differences'):
        path = nov / ('menu-frozen-' + group + '-disposition')
        with zipfile.ZipFile(path / 'formal-replay.zip') as z:
            for row in readcsv(path / 'by-request.csv'):
                i = int(row['index'])
                req = requests[i-1]
                assert row['analysis'] == req['key'] and row['lens'] == req['lens']
                raw = z.read(f'formal/{i:04}/data.json')
                assert sha(raw) == row['originalWorkbenchDataSha256']
                first, units = data_vector(json.loads(raw), req['key'])
                current = (work / 'analyses' / f'{i:04}' / 'data.json').read_bytes()
                second, current_units = data_vector(json.loads(current), req['key'])
                assert units == current_units and first.shape == second.shape
                assert np.array_equal(np.isfinite(first), np.isfinite(second))
                finite = np.isfinite(first)
                delta = np.abs(first[finite]-second[finite])
                changes.append(dict(index=i, lens=req['lens'], key=req['key'], directNov=row['frozenVerdict'],
                    directDec=req['conclusion'], historicalContract=row['referenceContract'],
                    vector=units, numbers=len(delta), numbersChanged=np.count_nonzero(delta),
                    largestChange=delta.max(), novSha256=sha(raw), decSha256=sha(current)))
    assert len(changes) == 50
    writecsv('fixed-output-changes.csv', sorted(changes, key=lambda x:x['index']))

    status = []
    for a,b in zip(old,requests):
        if b['conclusion'] != 'Incomparable':
            continue
        i = int(b['index'])
        outcome = ('NoCanonicalRequest' if not b['executionExit'] else
                   'NoResult' if b['executionExit'] != '0' else
                   load(work / 'analyses' / f'{i:04}' / 'data.json')['outcome'])
        status.append(dict(index=i,lens=b['lens'],key=b['key'], directDec=b['conclusion'],
            executionNov=a['currentFixedWorkbenchOutcome'], executionDec=outcome, reason=b['reason']))
    assert len(status) == 427
    writecsv('incomparable.csv', status)


verified = set()
models = load(dec / 'interim-models.json')
requests = readcsv(dec / 'requests.csv')
old = readcsv(nov / 'menu-all95-current-replay/by-request.csv')
jobs = load(work / 'rows.json')
assert len(requests) == len(old) == len(jobs) == 3024
fft_results()
reconcile()
frozen_changes()

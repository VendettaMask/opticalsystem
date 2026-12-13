"""Independent power budget per flight. No correction to native or product readings."""
from pathlib import Path
import cmath
import csv
import json
import math

folder = Path(__file__).resolve().parent
data = json.loads((folder / 'native-closure.json').read_bytes())
rows = []


def dot(a, b):
    return sum(x*y for x, y in zip(a, b, strict=True))


def vector(seg, labels):
    return tuple(seg[k] for k in labels)


def launch(k):
    x, y, z = k
    d = math.hypot(y, z)
    b = cmath.rect(.8, math.pi / 4)
    return .6*d, (b*z-.6*x*y)/d, (-b*y-.6*x*z)/d


def fresnel(seg, s, p):
    reflected = seg['status'] == 'Reflected'
    assert reflected or seg['status'] == 'Transmitted'
    n1 = seg['index']
    n2 = .7+7j if reflected else 1.
    ci = abs(dot(vector(seg, 'lmn'), vector(seg, ['xNorm', 'yNorm', 'zNorm'])))
    ct = cmath.sqrt(1-(n1/n2)**2*(1-ci*ci))
    rs = abs((n1*ci-n2*ct)/(n1*ci+n2*ct))**2
    rp = abs((n2*ci-n1*ct)/(n2*ci+n1*ct))**2
    return s*(rs if reflected else 1-rs), p*(rp if reflected else 1-rp)


def budget(case, index, flight, model_in, model_out, observed, select_field):
    scalar = flight['intensity']
    field = math.fsum(flight['e'+a+b]**2 for a in 'xyz' for b in 'ri')
    factor = model_out / model_in
    # Attribute observed - model_out to propagated input error, reference norm
    # mismatch and the independent interface/detector residual. All are in W.
    inherited = (scalar-model_in)*factor
    closure = (field-scalar)*factor if select_field else 0.
    residual = observed - (field if select_field else scalar)*factor
    rows.append(dict(case=case['angle'] if 'angle' in case else 'flag'+str(case['flag']),
        step=case['step'], flight=index, object=flight['hitObj'], event=flight['status'],
        distanceMm=flight['pathLength'], scalarW=scalar, fieldW=field, closureW=field-scalar,
        sourceForMeasurement='field' if select_field else 'scalar',
        expectedInputW=model_in, expectedTransfer=factor, expectedOutputW=model_out,
        observedOutputW=observed, rawOutputDiffW=observed-model_out,
        inheritedW=inherited, localClosureContributionW=closure, residualW=residual,
        decompositionRoundingW=observed-model_out-math.fsum((inherited,closure,residual))))


assert len(data['detector']) == 80 and len(data['led']) == 48
for case in data['detector']:
    src, end = case['segments']
    e = launch(vector(src, 'lmn'))
    components = [1., abs(e[0])**2, abs(e[1])**2, abs(e[2])**2, abs(e[0])**2+abs(e[1])**2]
    budget(case, 1, end, 1., components[case['flag']], case['power'], case['flag'] != 0)

for case in data['led']:
    src, *flights = case['segments']
    k = vector(src, 'lmn')
    axis = -k[1]/math.hypot(*k[:2]), k[0]/math.hypot(*k[:2]), 0.
    s = abs(dot(launch(k), axis))**2
    p = 1-s
    for index, flight in enumerate(flights, 1):
        model_in = s+p
        terminal = index == len(flights)
        if not terminal:
            assert abs(dot(vector(flight, 'lmn'), axis)) < 1e-13
            assert abs(dot(vector(flight, ['xNorm','yNorm','zNorm']), axis)) < 1e-13
            s, p = fresnel(flight, s, p)
        observed = case['power'] if terminal else flights[index]['intensity']
        budget(case, index, flight, model_in, s+p, observed, not terminal)

assert len(rows)==208
with (folder/'segment-attribution.csv').open('w',newline='',encoding='utf8') as out:
    w = csv.DictWriter(out,fieldnames=rows[0].keys())
    w.writeheader()
    w.writerows(rows)
summary = {}
for key in dict.fromkeys((r['case'],r['flight']) for r in rows):
    group = [r for r in rows if (r['case'],r['flight'])==key]
    assert len(group)==16
    summary['case=%s, flight=%d'%key] = dict(event=group[0]['event'],maxAbs={k:max(abs(r[k]) for r in group)
        for k in ('rawOutputDiffW','inheritedW','localClosureContributionW','residualW','decompositionRoundingW')})
(folder/'attribution-summary.json').write_text(json.dumps(summary,indent=2),encoding='utf-8')
for k,s in summary.items():
    print(k,s['event'],*[f'{v:.5g}' for v in s['maxAbs'].values()])

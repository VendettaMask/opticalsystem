"""Compare each measured interface coefficient independently of the preceding flight."""
from pathlib import Path
import csv
import json
import math
import sys

folder = Path(__file__).resolve().parent
native = json.loads((folder / 'native-sweep.json').read_bytes())['captures']
current = json.loads((folder / (sys.argv[1] if len(sys.argv)>1 else 'core-current.json')).read_bytes())
assert len(native) == len(current) == 160
rows = []
for capture, result in zip(native, current, strict=True):
    assert (capture['file'], capture['step']) == (result['file'], result['step'])
    flights = capture['segments'][1:]
    trace = result['segments']
    assert len(flights) == len(trace)
    # Forward prediction based only on Core's path and input wavelength.
    # This deliberately exposes the sensitivity of non-quadrature floating
    # phase pairs. Never feed a predicted reading back into optical power.
    previous_opl = 0.
    phase_factor = 1.
    assert capture['ray']['wlUM'] == .46
    for j, arrival in enumerate(flights[:-1]):
        phase = math.tau * (trace[j]['opl'] - previous_opl) / .00046
        previous_opl = trace[j]['opl']
        phase_factor *= math.sin(phase)**2 + math.sin(phase + math.pi/2)**2
        predicted = trace[j+1]['flux'] * phase_factor
        incident = math.fsum(arrival['e'+a+b] ** 2 for a in 'xyz' for b in 'ri')
        outgoing = flights[j+1]['intensity']
        computed = trace[j+1]['flux'] / trace[j]['flux']
        observed = outgoing / incident
        rows.append(dict(degrees=capture['angle'], step=result['step'], surface=arrival['hitObj'],
                         nativeIncidentW=arrival['intensity'], nativeFieldW=incident,
                         nativeOutgoingW=outgoing, coreOutgoingW=trace[j+1]['flux'],
                         nativeFraction=observed, coreFraction=computed,
                         fractionDiff=abs(computed-observed),
                         fieldPowerDiffW=abs(incident-arrival['intensity']),
                         phasePredictionW=predicted,
                         phasePredictionResidualW=abs(predicted-outgoing),
                         rawDiffW=abs(trace[j+1]['flux']-outgoing)))
with (folder/'interfaces.csv').open('w', newline='', encoding='utf8') as stream:
    writer = csv.DictWriter(stream, fieldnames=rows[0].keys())
    writer.writeheader()
    writer.writerows(rows)
summary = []
for angle in sorted({r['degrees'] for r in rows}):
    group = [r for r in rows if r['degrees']==angle]
    original = [r for r in group if r['step']==0]
    summary.append(dict(degrees=angle, interfaces=len(group),
        fractionMax=max(r['fractionDiff'] for r in group),
        fieldPowerMaxW=max(r['fieldPowerDiffW'] for r in group),
        rawOriginalMaxW=max(r['rawDiffW'] for r in original),
        rawOriginalPass=all(r['rawDiffW']<=1e-12 for r in original),
        predictedOriginalMaxResidualW=max(r['phasePredictionResidualW'] for r in original),
        predictedSweepMaxResidualW=max(r['phasePredictionResidualW'] for r in group)))
assert len(rows)==224
(folder/'interface-summary.json').write_text(json.dumps(summary,indent=2),encoding='utf8')
print(len(rows), 'interfaces, maximum phase prediction residual W',
      max(r['phasePredictionResidualW'] for r in rows))

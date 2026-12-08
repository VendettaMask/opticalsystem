"""Compare original saved-ray captures in radiometric watts; never certify invalid references."""
import json
import math
from pathlib import Path

root = Path(__file__).resolve().parent
rows = []
for current_path in sorted(root.glob('current-*.json')):
    current = json.loads(current_path.read_text(encoding='utf8'))
    native_path = root / current_path.name.replace('current-', 'native-', 1)
    native = json.loads(native_path.read_text(encoding='utf8'))
    assert current['sha256'].lower() == native['sha256'].lower()
    assert native['detectorReadProtocol'] == 'RectangleData0/ColorData1PixelNumber'
    flags_match = [native['trace'][key] for key in ('split', 'polarized', 'scatter')] == [v == '1' for v in native['settings'][6:9]]
    eligible = native['trace']['referenceEligible'] and flags_match
    result = dict(file=current['file'], originalSha256=current['sha256'], rays=current['rays'],
                  nativeFlagsMatch=flags_match, nativeTrace=native['trace'], nativeReferenceEligible=eligible,
                  verdict='Measured only; no acceptance threshold or Monte Carlo equivalence is inferred' if eligible
                  else 'Not eligible: native trace stopped on geometry errors or changed the requested flags',
                  currentSourcePowerWatts=current['EnergyBalance']['SourcePowerWatts'], detectors=[])
    for detector in current['detectors']:
        target = next(d for d in native['detectors'] if d['number'] == detector['number'])
        assert detector['shape'] == target['shape'] and detector['units'] == 'watts'
        actual, expected = detector['flux'], target['flux']
        assert len(actual) == len(expected) and all(math.isfinite(p) for p in actual + expected)
        errors = [abs(a-b) for a,b in zip(actual,expected)]
        index = max(range(len(errors)), key=errors.__getitem__)
        width = detector['shape'][1]
        result['detectors'].append(dict(number=detector['number'], units='watts', shape=detector['shape'],
            currentHits=detector['hits'], nativeHits=target['hits'], currentTotal=sum(actual), nativeTotal=sum(expected),
            maximumAbsolutePixelError=max(errors), rmsPixelError=math.sqrt(sum(e*e for e in errors)/len(errors)),
            maximumPixel=dict(x=index % width,y=index // width, current=actual[index],native=expected[index])))
    rows.append(result)
(root/'new-originals-pixel-comparison.json').write_text(json.dumps(rows,indent=2),encoding='utf8')
for row in rows:
    print(row['file'], 'eligible:', row['nativeReferenceEligible'])
    for d in row['detectors']:
        print(' detector',d['number'],'hits',d['currentHits'],d['nativeHits'],'max W',d['maximumAbsolutePixelError'],
              'total W',d['currentTotal'],d['nativeTotal'])

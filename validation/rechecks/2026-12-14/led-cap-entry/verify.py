"""Check the complete LED detector grids and independent cap controls."""
import argparse
import hashlib
import json
import re
import sys
from pathlib import Path
from xml.etree import ElementTree

import numpy as np


HERE = Path(__file__).resolve().parent
ARCHIVE = HERE.parents[1] / '2026-12-13'
sys.path.insert(0, str(ARCHIVE / 'led-input'))
from compare import compare


def read(path):
    return json.loads(path.read_bytes())


def edges(rows):
    result = {}
    for name, sign in [('forward', 1), ('reverse', -1)]:
        selected = [row for row in rows if row['sign'] == sign]
        assert len(selected) == 9
        result[name] = dict(
            tested=1_800 * len(selected),
            failures=sum(row['bad'] for row in selected),
            bodyFailures=sum(row['bodyBad'] for row in selected),
            occluded=sum(row['blocked'] for row in selected),
            maxPositionErrorMm=max(row['worst'] for row in selected),
        )
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('capture', type=Path)
    parser.add_argument('--trx', type=Path, required=True)
    parser.add_argument('--strict-trx', type=Path)
    parser.add_argument('--output', type=Path, default=HERE / 'summary.json')
    args = parser.parse_args()

    old = read(ARCHIVE / 'led-physics/after/full.json')
    captures = {name: read(args.capture / f'full-{name}.json') for name in ('fixed', 'edited', 'reopened')}
    current = captures['fixed']
    core = current['hash']
    assert current == {**old, 'hash': core}
    assert captures['edited'] == captures['reopened']
    source_sha = read(ARCHIVE / 'crystal/native-led.json')['cases']['led']['sha'].upper()
    full = {}
    for state, doc in captures.items():
        assert doc['hash'] == core and doc['SourceSha256'] == source_sha
        native_state = 'original' if state == 'fixed' else state
        reference = np.array(read(ARCHIVE / f'crystal/native-led-{native_state}.json'))
        full[state] = compare(doc, reference)

    before = edges(read(ARCHIVE / 'led-physics/after/edge.json'))
    after = edges(read(args.capture / 'edge.json'))
    assert all(row['failures'] == row['bodyFailures'] == row['occluded'] == 0
               and row['maxPositionErrorMm'] <= 1e-11 for row in after.values())
    power = read(args.capture / 'power.json')
    assert len(power) == 6
    maximum_fresnel_error = max(abs(item['delta']) for item in power)
    assert maximum_fresnel_error <= 1e-12

    paired = read(args.capture / 'launches.json')
    assert paired['core'] == core and paired['fixedAngles'] == 15
    assert [sample['launches'] for sample in paired['results']] == [512, 8192]

    identity_file = args.capture / 'scene-hashes.json'
    identity = read(identity_file) if identity_file.is_file() else None
    if identity is not None:
        assert all(identity['Before'][key] != identity['After'][key] for key in ('full', 'array'))
        assert all(identity['Before'][key] == identity['After'][key] for key in ('cut', 'disabled'))

    test_run = ElementTree.parse(args.trx)
    counts = test_run.find('.//{*}Counters').attrib
    total, executed, passed = (int(counts[key]) for key in ('total', 'executed', 'passed'))
    assert total == executed == passed
    strict_power = None
    if args.strict_trx:
        strict = ElementTree.parse(args.strict_trx)
        strict_power = dict(
            toleranceWatts=1e-12,
            trxSha256=hashlib.sha256(args.strict_trx.read_bytes()).hexdigest(),
            outcomes=[
                dict(name=row.attrib['testName'], outcome=row.attrib['outcome'],
                     maximumErrorWatts=max((float(value) for value in re.findall(
                         r'Actual:\s+([0-9.eE+-]+)', row.findtext('.//{*}Message', default=''))), default=None))
                for row in strict.findall('.//{*}UnitTestResult')
            ],
        )
    output = dict(
        coreSha256=core, sourceSha256=source_sha, edgesBefore=before, edgesAfter=after,
        maximumFresnelErrorWatts=maximum_fresnel_error, full=full, paired=paired,
        sceneIdentityControls=identity,
        originalIdenticalExceptCoreHash=True, editedAndReopenedIdentical=True,
        regressionTests=dict(passed=passed, trxSha256=hashlib.sha256(args.trx.read_bytes()).hexdigest()),
        strictPower=strict_power,
    )
    args.output.write_text(json.dumps(output, indent=2) + '\n', encoding='utf8')
    print(f"{after['forward']['tested'] + after['reverse']['tested']:,} edge rays, "
          f"{sum(s['launches'] for s in paired['results']):,} paired launches, "
          f"{sum(doc['LaunchedRays'] for doc in captures.values()):,} full-model launches, "
          f"{passed} regression tests.")


if __name__ == '__main__':
    main()

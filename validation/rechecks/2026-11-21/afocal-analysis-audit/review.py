"""Summarize bounded unit/applicability diagnostics, not numerical certification."""
import json
import hashlib
import xml.etree.ElementTree as ET
from pathlib import Path

root = Path(__file__).resolve().parent
repo = root.parents[3]
before = json.loads((root / 'riflescope-before.json').read_text(encoding='utf-8-sig'))
after = json.loads((root / 'riflescope-after.json').read_text(encoding='utf-8-sig'))
rechecks = {r['analysis']: r for r in json.loads((root / 'field-grid-recheck.json').read_text(encoding='utf-8-sig'))['results']}
old = {r['analysis']: r for r in before['results']}
imaging = {'Image Simulation', 'Geometric Image Analysis', 'Geometric Bitmap Image Analysis',
           'Partially Coherent Image Analysis', 'Extended Diffraction Image Analysis'}
physical = {'Single Ray Trace', 'Footprint Diagram', 'Angle vs Image Height',
            'Angle vs Image Height - Through Pupil', 'Angle vs Image Height - Through Field',
            'Incoherent Irradiance', 'Y-Ybar', 'Pupil Aberration', 'Vignetting Diagram'}
reports = {'First Order', 'Cardinal Points Data', 'Prescription Report', 'System Data Report', 'Classified Data Report',
           'Seidel Coefficients', 'Seidel Diagram'}
rows, changes = [], []
for initial in after['results']:
    name = initial['analysis']
    final = rechecks.get(name, initial)
    units = sorted({s['xUnit'] + ' / ' + s['yUnit'] for s in final.get('series', [])})
    if name in imaging:
        decision = 'Finite image-pixel pipeline; now explicitly not applicable in afocal space'
    elif name.startswith('Non-Sequential'):
        decision = 'No NSC objects/detectors in this sequential prescription; unrelated applicability'
    elif name == 'Relative Illumination':
        decision = 'Existing finite-conjugate irradiance definition; not applicable'
    elif name in physical:
        decision = 'Physical intersections/pupil geometry; keep length or prescribed angular units'
    elif name in reports:
        decision = 'Prescribed paraxial/report quantities; lengths and waves remain meaningful by definition'
    elif name == 'Grid Distortion':
        decision = 'Object-field inverse mapping: angle-field tangents are dimensionless; concurrent geometry fix'
    elif name == 'Light Source Analysis':
        decision = 'Input-source distribution; does not imply angular image mapping is implemented'
    elif name == 'Foucault Analysis':
        decision = 'Angular FFT knife position plus pupil-plane output; concurrent Foucault implementation'
    else:
        decision = 'Uses existing afocal angular/diopter or normalized/wavefront domain; unit smoke only'
    budget = '15 s initial limit; explicit 3-point/3×3 recheck' if name in rechecks else ''
    rows.append(dict(analysis=name, outcome=final['outcome'], units=units, decision=decision, budget=budget,
                     nonfinite=sum(s['nonfinite'] for s in final.get('series', []))))
    prior = old[name]
    setting_keys = sorted(k for k in set(prior.get('settings', {})) | set(initial.get('settings', {}))
                          if prior.get('settings', {}).get(k) != initial.get('settings', {}).get(k))
    prior_signature = [(s['count'], s['minimumX'], s['maximumX'], s['minimumY'], s['maximumY']) for s in prior.get('series', [])]
    current_signature = [(s['count'], s['minimumX'], s['maximumX'], s['minimumY'], s['maximumY']) for s in initial.get('series', [])]
    if setting_keys or prior_signature != current_signature or prior['outcome'] != initial['outcome']:
        changes.append(dict(analysis=name, beforeOutcome=prior['outcome'], afterOutcome=initial['outcome'],
                            changedSettingKeys=setting_keys, rangeSummaryChanged=prior_signature != current_signature))
counts = {outcome: sum(r['outcome'] == outcome for r in rows) for outcome in sorted({r['outcome'] for r in rows})}
(root / 'inventory-review.json').write_text(json.dumps(dict(scope='Unit/applicability smoke; not result-level parity',
    counts=counts, results=rows, initialSummaryChanges=changes), indent=2, ensure_ascii=False), encoding='utf-8')
lines = ['# 80-entry unit and applicability review', '',
    'Raw requested/effective diagnostic settings, axes, units, scalar metadata and outcomes are in the JSON files. '
    'The five timeouts remain in the initial record; the separately identified smaller-grid run is used below. '
    'Success here means execution with finite plotted coordinates and reviewed domain units, not external numerical accuracy.', '',
    '| Analysis | Outcome | Typed axes (X / Y) | Review |', '|---|---|---|---|']
for row in rows:
    review = row['decision'] + ('. ' + row['budget'] if row['budget'] else '')
    lines.append('| ' + ' | '.join([row['analysis'], row['outcome'], '; '.join(row['units']) or 'scalar/report', review]) + ' |')
(root / 'inventory-review.md').write_text('\n'.join(lines) + '\n', encoding='utf-8')
sources = [repo / 'src/OpticalSystemDesign.App/Assets/SequentialExamples/Afocal' / name
           for name in ['Afocal Riflescope.ZMX', 'Beam Expander.ZMX', 'Binocular_System.ZMX']]
sources += [repo / p for p in [
    'src/OpticalSystemDesign.Core/Analysis/AnalysisModels.cs',
    'src/OpticalSystemDesign.Core/Analysis/Focus/ThroughFocusAnalyses.cs',
    'src/OpticalSystemDesign.Core/Analysis/ImageSimulationEngine.cs',
    'src/OpticalSystemDesign.Application/Contracts/WorkspaceContracts.cs',
    'src/OpticalSystemDesign.Application/Runtime/WorkbenchRuntime.Analysis.AfocalAudit.cs',
    'src/OpticalSystemDesign.App/Panels/Analysis/AnalysisPanel.Results.cs',
    'src/OpticalSystemDesign.App/Panels/Analysis/AnalysisPanel.Plots.cs',
    'tests/OpticalSystemDesign.Tests/AfocalAnalysisAuditTests.cs']]
hashes = [dict(path=str(p.relative_to(repo)), sha256=hashlib.sha256(p.read_bytes()).hexdigest()) for p in sources]
(root / 'source-identity.json').write_text(json.dumps(hashes, indent=2), encoding='utf-8')
print(json.dumps(dict(entries=len(rows), counts=counts, nonfinite=sum(r['nonfinite'] for r in rows), changedSummaries=changes), ensure_ascii=False))

test_runs = ['afocal-audit-verified.trx', 'afocal-audit-caption-recheck.trx']
final_tests, runs = {}, []
for name in test_runs:
    tree = ET.parse(root / 'results' / name)
    results = tree.findall('.//{*}UnitTestResult')
    runs.append(dict(file='results/' + name, passed=sum(r.attrib['outcome'] == 'Passed' for r in results),
                     failed=sum(r.attrib['outcome'] == 'Failed' for r in results), total=len(results)))
    for result in results:
        final_tests[result.attrib['testId']] = dict(name=result.attrib['testName'], outcome=result.attrib['outcome'], run=name)
assert len(final_tests) == 68 and all(t['outcome'] == 'Passed' for t in final_tests.values())
verification = dict(scope='68 unique targeted cases: first batch plus specific final caption rechecks; no duplicate counting',
    runs=runs, unique=68, passed=68, failed=0, tests=list(final_tests.values()))
(root / 'verification.json').write_text(json.dumps(verification, indent=2, ensure_ascii=False), encoding='utf-8')
print('Final targeted verdict: 68 unique passed; 67/68 first batch, 3/3 specific rechecks (overlap deduplicated).')

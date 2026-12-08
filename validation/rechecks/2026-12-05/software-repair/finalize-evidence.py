"""Freeze provenance notes and the non-build evidence inventory."""
import hashlib
import json
from pathlib import Path

root=Path(__file__).resolve().parent
notes={
    'native-fringes-power-audit.json': 'The control also adds a two-sided absorbing 100 x 100 mm, 25 x 25 pixel detector at global z=-30 mm; the embedded only-source-replaced description is incomplete. Original numerical arrays are unchanged.',
    'native-Lightning Trace Demonstration 1-safe-grid-reader.json': 'Non-authoritative intermediate: Color Safe API returned a flattened 10000 x 1 array, not the physical 100 x 100 dimensions. The authoritative capture verifies individual color pixels and the physical grid.',
    '*-invalid-reader.json': 'Not eligible: a rectangle detector API was used for a color detector. Retained solely as a failed reader record.',
    'native-logs/native-grating-launch.log': 'Failed optional ZRD read; no ray-path result or propagation certification is inferred.',
    'material-first.trx, material-binding.trx, beer-control.trx, grating-control.trx': 'Experimental full absolute-power gate failed. Later spatial-fraction controls do not convert that full-power failure to a pass.',
}
(root/'provenance-notes.json').write_text(json.dumps(notes,indent=2,ensure_ascii=False),encoding='utf8')
field=json.loads((root/'reproducer-field-control.json').read_text(encoding='utf8'))
assert all(r['sourceFieldsRetained'] and all(e['withinOriginalGate'] for e in r['errors']) for r in field)
rows=[]
for path in sorted(root.rglob('*')):
    relative=path.relative_to(root)
    if not path.is_file() or any(p in ('bin','obj') for p in relative.parts) or path.name=='evidence-inventory.json':continue
    payload=path.read_bytes()
    rows.append(dict(path=relative.as_posix(),bytes=len(payload),sha256=hashlib.sha256(payload).hexdigest()))
(root/'evidence-inventory.json').write_text(json.dumps(rows,indent=2,ensure_ascii=False),encoding='utf8')
print(json.dumps(dict(files=len(rows),bytes=sum(r['bytes'] for r in rows),reproducerFieldGatePassed=True)))

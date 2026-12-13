"""Audit position codes separately from intensity in native planar controls."""
import csv
import json
from hashlib import sha256
from pathlib import Path

here = Path(__file__).resolve().parent
lines = (here / 'bin/kernels/data.jsonl').read_bytes().splitlines()
records = [json.loads(line) for line in lines]
by_key = {(r['w'], r['h'], r['delta'], r['size'], r['fields']): r for r in records}
assert len(by_key) == len(records) == 140
rows = []
for key, line in zip(by_key, lines, strict=True):
    w, h, delta, size, fields = key
    r = by_key[key]
    base = by_key[w, h, delta, 32, 3]
    assert r['scale'] == base['scale']
    row = dict(width=w, height=h, edgeShift=delta, psf=size, grid=fields,
               baseline=(size, fields)==(32, 3), sha256=sha256(line).hexdigest())
    n = changes = address = max_delta = 0
    for axis, span in [('row', w), ('col', h)]:
        assert len(r[axis]) == len(base[axis]) == 2
        for label, values, ref in zip(('third','half'),r[axis],base[axis],strict=True):
            assert len(values) == len(ref) == span
            row[f'{axis}_{label}_penultimate'] = values[-2]
            for a,b in zip(values,ref,strict=True):
                n += 1
                changes += a != b
                address += (a-1)//4 != (b-1)//4
                max_delta = max(max_delta,abs(a-b))
    row.update(values=n, byteChanges=changes, maxByteDifference=max_delta, codeChanges=address)
    rows.append(row)
variant = [r for r in rows if not r['baseline']]
assert len(variant)==70 and all((r['width'],r['height'])==(640,480) for r in variant)
assert max(r['maxByteDifference'] for r in variant)==1
assert sum(r['codeChanges'] for r in variant)==0
for r in rows:
    if r['width']==640 and r['height']==480 and r['edgeShift'] in (1.02,1.04,1.056,1.058):
        assert r['row_third_penultimate']==r['row_half_penultimate']==(254 if r['edgeShift']==1.058 else 0)
with (here/'kernels.csv').open('w',newline='',encoding='utf8') as stream:
    writer = csv.DictWriter(stream,fieldnames=list(rows[0]))
    writer.writeheader()
    writer.writerows(rows)
print('controls',len(rows),'alternate codes',sum(r['values'] for r in variant),
      'different bytes',sum(r['byteChanges'] for r in variant),'code changes',sum(r['codeChanges'] for r in variant))

"""Decode the rightmost ten lattice displacements in two rows of every native plane control."""
from pathlib import Path
from hashlib import sha256
import json, csv

here = Path(__file__).resolve().parent
rows = []
for batch, count in (('sweep',229), ('phases',156), ('boundaries',186)):
    path = here/'bin'/batch/'data.jsonl'
    data = path.read_bytes().splitlines()
    assert len(data)==count
    for line in data:
        item = json.loads(line)
        w,h = item['w'],item['h']
        row = dict(batch=batch, width=w, height=h, delta=item['delta'], scale=item['scale'],
                   inputRecordSha256=sha256(line).hexdigest())
        for y, channel in zip(('third','half'), item['row']):
            assert len(channel)==w
            for i in range(w-10,w):
                # Input values are 4*(x mod 64)+3. Zero is outside that codebook.
                r = channel[i]
                row[f'{y}_x_minus_{w-i}'] = ((r-1)//4-i+32)%64-32 if r else ''
        rows.append(row)
boundary_rows = [r for r in rows if r['batch']=='boundaries']
rows = [r for r in rows if r['batch']!='boundaries']
assert len(rows)==385 and len(boundary_rows)==186
assert {r['width'] for r in boundary_rows}=={320,640,1280} and all(r['height']==340 for r in boundary_rows)
with (here/'boundaries.csv').open('w', newline='', encoding='utf8') as stream:
    out = csv.DictWriter(stream,fieldnames=list(boundary_rows[0]))
    out.writeheader()
    out.writerows(boundary_rows)
for key in ('third_x_minus_2','half_x_minus_2'):
    result = {r['delta']:r[key] for r in rows if r['batch']=='sweep' and r['width']==640}
    assert result[1]==1 and result[1.058]==1
    assert all(result[1+j*.002]=='' for j in range(8,29))
with (here/'controls.csv').open('w', newline='', encoding='utf8') as stream:
    out = csv.DictWriter(stream,fieldnames=list(rows[0]))
    out.writeheader()
    out.writerows(rows)
print(len(rows),'controls, widths',sorted({r['width'] for r in rows}))

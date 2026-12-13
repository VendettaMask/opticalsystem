from pathlib import Path
import hashlib,json
g=Path(__file__).resolve().parent
root=g.parents[4]
study=root/'artifacts/validation/accuracy-20261212/study'
rows=json.loads((study/'rows.json').read_bytes())
models=json.loads((study/'models.json').read_bytes())
def payload(i):
    source=Path(rows[i-1]['legacyPath'])/'native'/'data.json'
    data=source.read_bytes()
    return hashlib.sha256(data).hexdigest(),json.loads(data)
out={}
for key in [340,362,444,2158]:
    row=rows[key-1]
    psfHash,a=payload(key)
    throughHash,b=payload(key+7)
    grid,=a['dataGrids']
    assert grid['nx']==grid['ny']==32 and grid['dx']==grid['dy']==.25 and grid['minX']==grid['minY']==-4
    curve,=b['dataSeries']
    assert len(curve['x'])==101 and len(curve['y'])==101
    settings=json.loads((study/f'analyses/{key:04}/data.json').read_bytes())['values']
    out[str(key)]=dict(lens=row['lens'],source=models[row['lensIndex']-1]['sourceSha256'],configuration=row['configuration'],wave=settings['WavelengthNumber'],psfSha256=psfHash,throughSha256=throughHash,grid=grid['values'],focus=curve['x'],mtf=curve['y'])
(g/'native-huygens.json').write_text(json.dumps(out,separators=(',',':')))

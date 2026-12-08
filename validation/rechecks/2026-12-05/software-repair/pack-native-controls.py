"""Retain exact native property-control files once, with a verified alias index."""
import hashlib
import json
from pathlib import Path
import zipfile

root=Path(__file__).resolve().parent
paths=sorted(p for p in root.iterdir() if p.is_file() and
    (p.name.startswith('native-propert') and p.suffix.lower() in ('.zda','.zmx')
     or p.name=='native-analytic-lens-trace-preference-0.zmx'))
archive=root/'native-property-controls.zip'
if archive.exists():raise RuntimeError('Refusing to replace an existing archive')
index=[]
canonical={}
with zipfile.ZipFile(archive,'x',compression=zipfile.ZIP_DEFLATED,compresslevel=9) as packed:
    for path in paths:
        payload=path.read_bytes();digest=hashlib.sha256(payload).hexdigest()
        if digest not in canonical:
            canonical[digest]=path.name;packed.writestr(path.name,payload)
        index.append(dict(path=path.name,entry=canonical[digest],sha256=digest,bytes=len(payload)))
with zipfile.ZipFile(archive) as packed:
    for item in index:
        original=(root/item['path']).read_bytes();restored=packed.read(item['entry'])
        assert original==restored and hashlib.sha256(restored).hexdigest()==item['sha256']
(root/'native-property-controls-index.json').write_text(json.dumps(dict(archive=archive.name,
    archiveSha256=hashlib.sha256(archive.read_bytes()).hexdigest(),files=index),indent=2),encoding='utf8')
for path in paths:path.unlink()
print(f'{len(paths)} source/control files retained as {len(canonical)} verified unique entries, {archive.stat().st_size} bytes')

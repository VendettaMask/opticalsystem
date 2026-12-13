import json, hashlib, zipfile
from pathlib import Path

g=Path(__file__).resolve().parent
root=g.parents[4]
dest=g/'obj'
dest.mkdir(exist_ok=True)
cases=[]
for kind,ids in [('close',[600,604,690,694]),('differences',[608,698])]:
    archive=root/f'validation/rechecks/2026-11-08/menu-frozen-{kind}-disposition/equivalent-definitions-verification.json'
    records=json.loads(archive.read_bytes())['rows']
    for i in ids:
        r=records[str(i)]
        def checked(b,ref):
            assert hashlib.sha256(b).hexdigest()==ref['sha256'].lower()
            return b
        for m in [1,0,3]:
            if m==1:
                source=checked((root/'src/OpticalSystemDesign.App/Assets/SequentialExamples'/r['lens']).read_bytes(), r['nativeSource'])
                data=checked((root/r['frozenNativeData']['path']).read_bytes(),r['frozenNativeData'])
            else:
                refs=[ref for ref in r['references'] if f'mode{m}' in ref.get('logicalPath',ref.get('member',''))]
                if not refs: continue
                def extract(end):
                    ref=next(ref for ref in refs if ref.get('logicalPath',ref['member']).endswith(end))
                    return checked(zipfile.ZipFile(root/ref['archive']).read(ref['member']),ref)
                source=extract('.zmx')
                data=extract('data.json')
            name=f'{i}-{m}'
            (dest/(name+'.zmx')).write_bytes(source)
            (dest/(name+'.json')).write_bytes(data)
            cases.append(dict(id=i,mode=m,source=hashlib.sha256(source).hexdigest(),native=hashlib.sha256(data).hexdigest(),policy=r['originalPolicy']['WavefrontError']))
(g/'inputs.json').write_text(json.dumps(cases,indent=2))

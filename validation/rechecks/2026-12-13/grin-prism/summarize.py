"""Summarize the independent ZRDs and the matching Core physical contact metrics."""
import hashlib, json, struct, gzip
from pathlib import Path
base=Path(__file__).resolve().parent
results=[]
for capture,folder in [('native',''),('supplemental','supplemental')]:
    sets=json.loads(gzip.decompress((base/(capture+'.json.gz')).read_bytes()))['sets']
    for trial in sets:
        name=trial['name']
        path=base/'native'/folder/name/'prism.zrd'
        data=path.read_bytes()
        assert struct.unpack_from('<i',data)[0]==2005
        hits=0
        power=0.
        i=8
        nr=0
        while i<len(data):
            n=struct.unpack_from('<i',data,i)[0];i+=4
            assert n>0
            for j in range(n):
                if struct.unpack_from('<i',data,i+j*240+8)[0]==4:
                    hits+=1
                    power+=struct.unpack_from('<d',data,i+j*240+40+12*8)[0]
            i+=240*n;nr+=1
        assert i==len(data)
        def compare(directory):
            rows=[json.loads(line) for line in (directory/(name+'-'+folder+'.jsonl')).read_text().splitlines()]
            assert nr==len(rows)
            return {**{k:sum(r[k] for r in rows) for k in ('native','local','matched','total')},
                    **{k:max(r[k] for r in rows) for k in ('pos','dir','opl','power','det')}}
        results.append(dict(capture=capture,case=name,dead=trial['status']['errors'],nativeInput=nr,detectorHits=hits,detectorW=power,
                       zrdSHA256=hashlib.sha256(data).hexdigest(),matchedAfter=compare(base),
                       matchedBefore=compare(base/'before-mirror')))
(base/'summary.json').write_text(json.dumps(results,indent=2),encoding='utf-8')

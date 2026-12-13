"""Verify report-only changes against the preserved raw before and after captures."""
import hashlib, json
from pathlib import Path

out = Path(__file__).resolve().parent
before = out/'before-face'
def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()

report = {}
for prefix in ('','boundary-'):
    native = prefix + 'native.json'
    local = prefix + 'local.json'
    old = json.loads((before/local).read_text())
    new = json.loads((out/local).read_text())
    source = json.loads((out/native).read_text())['sets']
    assert digest(before/native) == digest(out/native)
    count = 0
    changes = []
    for case, (original, fixed) in enumerate(zip(old,new,strict=True)):
        for ray,(initial,final) in enumerate(zip(original['traces'],fixed['traces'],strict=True)):
            for step,(a,b) in enumerate(zip(initial['segments'],final['segments'],strict=True),1):
                count += 1
                n = source[case]['rays'][ray]['hits'][step]
                assert b['face'] == n['hitFace'] and b['obj'] == n['hitObj']
                if a['face'] != b['face']:
                    changes.append(dict(case=original['name'],ray=ray+1,step=step,before=a['face'],
                                        after=b['face'],reference=n['hitFace']))
                    # Compare every other field including all coordinates, directions, normals,
                    # source powers, path lengths, object numbers, and geometric hashes.
                    a['face'] = b['face']
    assert old == new
    if not prefix:
        assert count == 619 and not changes
    else:
        assert count == 82 and [(x['ray'],x['step'],x['before'],x['after']) for x in changes]==[(1,1,3,0),(1,26,3,0)]
    report[native] = dict(sha256=digest(out/native),segments=count,changes=changes,allOtherFieldsIdentical=True)
print(json.dumps(report,indent=2))
(out/'face-delta.json').write_text(json.dumps(report,indent=2)+'\n')

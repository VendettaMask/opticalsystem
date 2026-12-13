"""Compare every detector cell, every controlled input, and serialized paired replays."""
from pathlib import Path
import hashlib
import json
import sys
import numpy as np

folder = Path(__file__).resolve().parent
sys.dont_write_bytecode = True
sys.path.insert(0, str(folder.parent / 'led-input'))
from compare import compare

def read(file):
    return json.loads(file.read_bytes())

def digest(file):
    return hashlib.sha256(file.read_bytes()).hexdigest()

crystal = folder.parent / 'crystal'
target = np.array(read(crystal / 'native-led-original.json'))
original_sha = read(crystal / 'native-led.json')['cases']['led']['sha']
stats = {}
before = read(folder/'before/full.json')
for version in ('before', 'candidate', 'after'):
    d = folder / version
    doc = read(d/'full.json')
    assert doc['SourceSha256'].lower() == original_sha
    q = compare(doc, target)
    q['hash'] = doc['hash']
    q['fullMatchExceptCodeHash'] = (doc == {**before, 'hash': doc['hash']})
    a = np.array(list(doc['detectors'][0]['flux'].values())).sum(axis=0)
    b = np.array(list(before['detectors'][0]['flux'].values())).sum(axis=0)
    q['changedCells'] = int(np.count_nonzero(a != b))
    q['maximumGridChange'] = float(np.max(abs(a-b)))
    edges = read(d/'edge.json')
    for name, sign in [('forward', 1), ('reverse', -1)]:
        items = [e for e in edges if e['sign']==sign]
        assert len(items)==9
        q[name] = dict(tested=1800*len(items), failures=sum(e['bad'] for e in items),
            occluded=sum(e['blocked'] for e in items), maxPositionDifference=max(e['worst'] for e in items))
    power = read(d/'power.json')
    for m, v in zip(power, read(folder/'before/power.json'), strict=True):
        for key in ['i','h','p','k','n','cos','T']:
            assert m[key] == v[key]
        assert m['energy']['SourcePowerWatts'] == 1
    q['maximumFresnelError'] = max(abs(m['delta']) for m in power)
    if version != 'candidate':
        q['traceHash'] = {f:digest(d/f) for f in ['fixed.json','sample.jsonl.gz','sample2.jsonl.gz']}
    stats[version] = q
    print(version,q['mae'],q['peak'],q['forward'],q['reverse'],q['maximumFresnelError'])
assert stats['after']['traceHash']==stats['before']['traceHash']
assert stats['after']['fullMatchExceptCodeHash']
assert stats['after']['forward']['failures']==0 and stats['after']['maximumFresnelError'] < 1e-12
(folder / 'audit.json').write_text(json.dumps(stats, indent=2)+'\n', encoding='utf-8')

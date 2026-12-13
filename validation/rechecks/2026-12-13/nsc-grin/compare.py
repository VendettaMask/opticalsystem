"""Compare every saved physical interval, including interior GRIN steps. Units are mm and W."""
import json, math, sys
from pathlib import Path

out = Path(__file__).resolve().parent
boundary = '--boundary' in sys.argv
prefix = 'boundary-' if boundary else ''
native = json.loads((out/(prefix+'native.json')).read_text())
local = json.loads((out/(prefix+'local.json')).read_text())
assert native['closed'] and len(native['sets']) == len(local) == (1 if boundary else 3)
rows = []
differences = []
for state, model in zip(native['sets'], local, strict=True):
    assert state['name'] == model['name'] and state['status']['succeeded'] and not state['status']['errors']
    assert len(state['rays']) == len(model['traces']) == 2
    lens, array = state['lens'], state['array']
    r, length, back = [float(p['value']) for p in lens['parameters']]
    dims = [float(p['value']) for p in array['parameters']]
    assert r == back and dims[:4] == [2,1,3,1] and dims[7:] == [1,0,0,0,1,0,0,0,1,0,0,0]
    def box(x,y,z):
        return [x-r,y-r,z,x+r,y+r,z+length]
    x,y,z = array['position']
    assert model['meshes'][1]['bounds'] == [box(*lens['position'])]
    assert model['meshes'][2]['bounds'] == [box(x,y+k*dims[5],z) for k in range(int(dims[2]))]
    energy = model['EnergyBalance']
    assert energy['SourcePowerWatts'] == sum(r['hits'][0]['intensity'] for r in state['rays']) == 2
    assert energy['EscapedPowerWatts'] == sum(r['hits'][-1]['intensity'] for r in state['rays']) == 2
    assert energy['TruncatedPowerWatts'] == energy['AbsorbedPowerWatts'] == 0
    for ray, branch in zip(state['rays'], model['traces'], strict=True):
        # First ZRD record is launch, last is the artificial escape tail. No objects
        # are hit on the tail. Its direction is the actual final output direction.
        hits = ray['hits']
        assert branch['reason'] == 'Escaped' and hits[-1]['status'] == 'Terminated'
        assert hits[-1]['hitObj'] == 0
        pos, incoming, outdir, path, power, interfaces = [], [], [], [], [], []
        cumulative = 0.
        for k, (ref, seg) in enumerate(zip(hits[1:-1], branch['segments'], strict=True), 1):
            assert ref['hitObj'] == seg['obj']
            if ref['hitFace'] != seg['face']:
                differences.append(dict(ray=ray['ray']['rayNumber'],segment=k,nativeFace=ref['hitFace'],
                                        modelFace=seg['face'],modelNormal=seg['normal'],
                                        nativeNormal=[ref[key] for key in ('xNorm','yNorm','zNorm')]))
            cumulative += ref['index'] * ref['pathLength']
            pos.append(math.dist(seg['p'], [ref[c] for c in 'xyz']))
            path.append(abs(seg['opl'] - cumulative))
            power.append(abs(seg['power'] - ref['intensity']))
            if ref['hitObj'] == 0:
                outdir.append(math.dist(seg['k'], [ref[c] for c in 'lmn']))
            else:
                prev = branch['segments'][k-2]['k'] if k > 1 else None
                if prev is not None:
                    incoming.append(math.dist(prev, [ref[c] for c in 'lmn']))
                if ref['insideOf'] == 2:
                    outdir.append(math.dist(seg['k'], [hits[k+1][c] for c in 'lmn']))
                interfaces.append(dict(segment=k,face=seg['face'],p=seg['p'],direction=seg['k'],
                                       cumulativeOpl=seg['opl'],power=seg['power']))
        row = dict(case=model['name'],ray=ray['ray']['rayNumber'],count=len(pos),maxPointMm=max(pos),
                   maxDirection=max(incoming+outdir),maxCumulativeOplMm=max(path),
                   maxPowerW=max(power),interfaces=interfaces)
        assert max(pos+path+incoming+outdir) < 1e-11 and max(power) == 0, row
        print(model['name'],row['ray'],len(pos),max(pos),max(incoming+outdir),max(path),max(power))
        rows.append(row)
(out/(prefix+'comparison.json')).write_text(json.dumps(dict(rays=rows,faceDifferences=differences),indent=2)+'\n')
assert not differences, differences

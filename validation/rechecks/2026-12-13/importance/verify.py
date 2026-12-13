"""Offline audit of the two independent native runs. Does not touch ZOSAPI or the application."""
from pathlib import Path
from math import fsum,sqrt
import hashlib,json
out=Path(__file__).resolve().parent
def load(name):return json.loads((out/(name+'.json')).read_text(encoding='utf-8'))
capture=load('capture')
assets=out.parents[3]/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'
zmx=assets/'Scattering'/capture['file']
assert hashlib.sha256(zmx.read_bytes()).hexdigest()==capture['sourceSha256']
assert hashlib.sha256((assets/'Objects/Sources/IESNA/Projector.ies').read_bytes()).hexdigest()==capture['projectorSha256']
changed=zmx.read_bytes().decode('utf-16').replace('NSCS 4 0 0 0 2 0 0 0 1 0 1','NSCS 4 0 0 0 2 0 0 0 1 0 0').encode('utf-16')
assert hashlib.sha256(changed).hexdigest()==capture['cases']['cleared']['inputSha256']
assert capture['sourceSha256']==capture['cases']['original']['inputSha256']
left,right=load('original-properties'),load('cleared-properties')
assert len(left)==len(right)==8
for index in range(1,9):
    key=str(index)
    assert left[key]['DrawData'].pop('ExportAsTriangles') is True
    assert right[key]['DrawData'].pop('ExportAsTriangles') is False
    assert left[key]==right[key]
assert capture['cases']['original']['retained']==capture['cases']['cleared']['retained']
for name,case in capture['cases'].items():
    assert case['inputRows']==case['resavedRows']
    assert len(case['inputRows'])==8
    t=case['trace']
    assert t['succeeded'] and t['deadRayErrors']==0 and t['numRays']==[1000000,1000000]
    for sensor in t['detectors']:
        pix=load(name+'-'+str(sensor['index']))
        assert sensor['shape']==[101,101] and len(pix)==10201
        assert max(pix)==sensor['maximumPixel'] and sum(pix)==sensor['sumPixels']
        assert sum(v!=0 for v in pix)==sensor['nonzero']
        print(name,sensor['index'],'declared',sensor['totalPower'],'summed',fsum(pix))
print('Eight NSCS 4 tail bits map exclusively to DrawData.ExportAsTriangles in the queried properties.')

from pathlib import Path
import json,math,struct,gzip,collections
def zrd(name):
 b=gzip.decompress(Path(name+'.zrd.gz').read_bytes());i=8
 while i<len(b):
  count=struct.unpack_from('<i',b,i)[0];i+=4
  yield [struct.unpack_from('<10i25d',b,i+j*240)for j in range(count)]
  i+=240*count
 assert i==len(b)

import numpy as np
from hashlib import sha256
import os
os.chdir(Path(__file__).resolve().parent)
native=json.loads(Path('native.json').read_bytes())
control=json.loads(Path('control.json').read_bytes())
assert native["closed"] and control["closed"]
result={"stages":{},"controls":{}}
for name in list(control['cases'])+['zrd','noshift','fraction','off','short','second','reverse']:
 data=list(zrd(name))
 info=(native['cases']|control['cases'])[name]
 assert sha256(gzip.decompress(Path(name+'.zrd.gz').read_bytes())).hexdigest().upper()==info['zrd']
 assert len(data)==info['rays'] and info['succeeded'] and not info['errors']
 counts=collections.Counter(sum(bool(s[0]&512)for s in row) for row in data)
 shifts=sum(bool(s[0]&1024)for row in data for s in row)
 k=[s[21] for row in data for s in row if s[0]&512]
 ratios=[abs(row[j+1][22]/row[j][22]-.45/.65)for row in data for j,s in enumerate(row[:-1])if s[0]&1024]
 err=max([abs(row[-1][22]-row[0][22]*(.45/.65 if any(t[0]&1024 for t in row) else 1.))for row in data])
 detectors={str(j):dict(count=sum(row[-1][2]==j for row in data),power=math.fsum(r[-1][22]for r in data if r[-1][2]==j))for j in(4,5)}
 case=dict(rays=len(data),counts=dict(counts),shiftCount=shifts,maxQuantumRatioError=max(ratios,default=None),maxFinalPowerError=err,detectors=detectors)
 if name=='zrd':
  assert all((r[-1][2]==4 and r[2][0]==1536 and r[4][0]==4)or (r[-1][2]==5 and r[2][0]==4 and r[3][0]==2)for r in data)
  case.update(meanCosine=np.mean([r[3][17] for r in data if r[2][0]==1536]),minCosine=min(r[3][17]for r in data if r[2][0]==1536),
              meanFirstFlight=np.mean(k),expectedCosine=.5*(1+math.cos(math.radians(10))),expectedConditionalFlight=.5-.5/math.expm1(1))
 result['controls'][name]=case
for name in ['original','edited','reopened']:
 core=json.loads(Path(name+'.json').read_bytes());ref=native['cases'][name]
 assert core['SourceSha256']==native['source'] and core['Launched']==ref['rays']==1000000 and not ref['errors'] and ref['succeeded']
 assert core['MoreThanOne']==0 and core['Changed']==core['Scattered'] and core['Terminated']=={'DetectorHit':1000000}
 expectedScatter=1-math.exp(-.5/(.5 if name=='original' else .75))
 stage=dict(rayCount=core['Launched'],theoreticalShiftProbability=expectedScatter,localShifts=core['Changed'],nativeShifts=1000000-round(ref['detectors']['5']['total']*1e6),
            energy=core['EnergyBalance'],geometry=core['geometry'],sha=sha256(Path(name+'.json').read_bytes()).hexdigest(),core=core['core'],detectors={})
 for obj,grid in enumerate(core['detectors'],4):
  a=np.array(list(grid['flux'].values())).sum(axis=0)
  b=np.frombuffer(gzip.decompress(Path(name+'-d'+str(obj)+'.bin.gz').read_bytes()),'<f8')
  assert len(a)==len(b)==10000 and abs(b.sum()-ref['detectors'][str(obj)]['total'])<1e-12
  assert list(grid['flux'])==(['2'] if obj==4 else ['1'])
  delta=a-b
  stage['detectors'][str(obj)]=dict(wavelength=list(grid['flux'])[0],pixels=len(a),localW=a.sum(),nativeW=b.sum(),deltaW=delta.sum(),
         theoreticalW=expectedScatter*.45/.65 if obj==4 else 1-expectedScatter,mae=abs(delta).mean(),peak=abs(delta).max(),rms=np.mean(delta**2)**.5,peakCell=int(np.argmax(abs(delta))))
 result['stages'][name]=stage
 print(name,stage['localShifts'],stage['nativeShifts'],stage['detectors'])
assert result['stages']['edited']['sha']==result['stages']['reopened']['sha']
Path('summary.json').write_text(json.dumps(result,indent=2)+'\n',encoding='utf8')

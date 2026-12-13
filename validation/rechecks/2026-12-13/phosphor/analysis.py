from pathlib import Path
import json,math,struct,gzip,collections,os,hashlib
import numpy as np
os.chdir(Path(__file__).resolve().parent)
def stream(name):
 with gzip.open(name+'.zrd.gz','rb') as f:
  f.read(8)
  while b:=f.read(4):
   count,=struct.unpack('<i',b)
   yield list(struct.iter_unpack('<10i25d',f.read(count*240)))
strict=json.load(open('original.json'))
continued=json.load(open('continued.json'))
assert strict['closed'] and continued['closed']
info={'strict':{}, 'continued':{}}
samples=[]
def source(r):
 a,b=r[:2]
 return tuple(a[12:18])
def control(label,name):
 flux=detector=0;counts=collections.Counter()
 for ray in stream(name):
  flux+=ray[0][22]
  detector+=sum(s[22]for s in ray if s[2]==5)
  counts[(ray[-1][0],ray[-1][2])]+=1
  if label=='continued'and ray[1][2]==3 and ray[1][3]==1 and len(ray)>2 and ray[2][5]==3:
   a,b=ray[1:3]
   shifted=bool(b[0]&262144)
   emitted=470*b[22]/ray[3][22] if shifted and len(ray)>3 and ray[3][22]>0 else np.nan
   samples.append([math.dist(a[12:15],b[12:15]),b[17],int(shifted),emitted])
 info[label]['zrd']={'records':sum(counts.values()),'requested':4096*25,'sourceW':flux,'detectorW':detector,
   'endings':{str(k):v for k,v in counts.items()}}
control('strict','saved-zrd')
control('continued','continued-zrd')
v=np.array(samples)
info['firstFlight']={'entered':len(samples),'shifted':int(v[:,2].sum()),'measuredMfp':v[:,0].sum()/v[:,2].sum(),
 'theoryMfp':10*6.02214076e23/(math.log(10)*1e5*3.1e17*1e3),'meanCosine':v[:,1].mean(),'meanSquaredCosine':(v[:,1]**2).mean(),
 'meanEmissionNm':np.nanmean(v[:,3])}
for key in ['original','edited','reopened']:
 data=Path('local-'+key+'.json').read_bytes()
 core=json.loads(data)
 assert core['SourceSha256']==continued['source']==strict['source']
 assert core['Launched']==2500000 and core['Changed']>0 and core['Scattered']>0
 assert core['geometry'][1]['faces']==6650
 detector=core['detectors'][0]
 assert len(detector['SpectralPowerWatts'])==10
 for label,detail,prefix in [('strict',strict,'saved-'),('continued',continued,'continued-')]:
  case=detail['cases'][key]
  assert case['rays']==100000 and not case['polarized'] and not case['split'] and case['scatter']
  assert case['ignoreErrors']==(label=='continued')
  ref=np.frombuffer(gzip.decompress(Path(prefix+key+'-d5.bin.gz').read_bytes()),dtype='<f8')
  a=sum(np.asarray(x) for x in detector['flux'].values())
  assert ref.shape==a.shape==(10000,)
  assert abs(ref.sum()-case['detectors']['5']['total'])<1e-12
  d=abs(ref-a)
  info[label][key]=dict(nativeComplete=False if not case['ignoreErrors'] and case['errors']>0 else None,
   localCount=core['Launched'],cells=len(a),sha=hashlib.sha256(data).hexdigest(),geometry=core['geometry'],ending=core['Terminated'],
   localW=a.sum(),nativeW=ref.sum(),absDeltaW=abs(a.sum()-ref.sum()),nativeDeadRayErrors=case['errors'],
   mae=d.mean(),peak=d.max(),peakCell=int(d.argmax()),rms=np.sqrt((d*d).mean()))
 assert core['EnergyBalance']['AccountedPowerWatts']==core['EnergyBalance']['SourcePowerWatts']
assert info['continued']['edited']['sha']==info['continued']['reopened']['sha']
Path('summary.json').write_text(json.dumps(info,indent=2)+'\n')
print(info['firstFlight'])
for l in info['strict'],info['continued']:
 print(l['zrd'])
 for name in ['original','edited','reopened']:
  print(name,*[l[name][x]for x in ['localW','nativeW','absDeltaW','mae','peak']])

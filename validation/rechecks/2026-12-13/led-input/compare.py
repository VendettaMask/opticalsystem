"""All-grid, same-launch, and independent high-precision controls. Never substitute a reference into a trace."""
from pathlib import Path
import math, gzip, json, hashlib, csv
from decimal import Decimal, getcontext
import numpy as np
getcontext().prec=80
base=Path(__file__).resolve().parent
def read(p):return json.loads(p.read_text(encoding='utf8'))
def digest(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def pair(directory,case):
 lines=(directory/'replay.log').read_text().splitlines()
 j=next(json.loads(t) for t in lines if t.startswith('{"name":"'+case+'"'))
 rr=[json.loads(t) for t in gzip.open(directory/(case+'.jsonl.gz'))]
 assert len(rr)==(512 if case=='sample' else 8192)
 full=[m for r in rr for m in r['matches']]
 sums={k:math.fsum(r[k] for r in rr)for k in ('ndead','errors','native','local','nativeHits','localHits','specLocal','specNative','nativeDiff','localDiff')}
 return dict(roots=len(rr),**j,**sums,
    inputMaximum={k:max(abs(r[k])for r in rr) for k in ('nError','inputPowerError','firstHit')},
    firstMisses=sum(not r['firstObject'] for r in rr),specularMatched=len(full),
    nativeUnmatchedRootIndices=[r['j'] for r in rr if len(r['matches'])!=r['specNative']],
    localUnmatchedRootIndices=[r['j'] for r in rr if len(r['matches'])!=r['specLocal']],
    pairedPowerSumError=math.fsum(m['error'] for m in full),
    matchedPowerAbove1eMinus12=sum(abs(m['powerErr'])>1e-12 for m in full),
    maximumAbsolute={k:max(abs(m[k]) for m in full) for k in ('hitPos','hitDir','pos','dirErr','nErr','powerErr','error')})
def fixed():
 with (base.parent/'led'/'analytic-order.csv').open() as f:
  reference={r['case']:r for r in csv.DictReader(f) if r['mode']=='analytic' and r['case'].startswith('LED-')}
 rows=read(base/'fixed.json')
 assert rows==read(base/'before'/'fixed.json')
 for row in rows:
  ref=reference['LED-'+str(row['angle'])]
  assert len(row['rows'])==int(ref['flight'])
  ideal=Decimal(ref['idealWatts']);native=Decimal(ref['nativeWatts']);last=Decimal(row['rows'][-1]['local'])
  yield dict(angle=row['angle'],mode=row['mode'],inputVectorDelta=row['launchDelta'],indexError=row['launchIndexDelta'],
        powerDelta=row['launchPowerDelta'],detected=row['detector'],last=float(last),native=float(native),
        physicalError=float(last-ideal),nativeDelta=float(last-native),disjointAt1eMinus12=abs(native-ideal)>Decimal('2e-12'),
        pixelsSumError=row['detector']-float(last),fsumError=math.fsum(row['pixels'])-float(last))
def compare(doc,target):
 a=np.array(list(doc['detectors'][0]['flux'].values())).sum(axis=0)
 assert doc['LaunchedRays']==1_000_000 and a.size==target.size==181*180
 diff=a-target
 return dict(branches=doc['TotalBranchCount'],hits=sum(sum(h)for h in doc['detectors'][0]['hits'].values()),cells=int(a.size),
  nativeW=float(target.sum()),localW=float(a.sum()),deltaW=float(diff.sum()),mae=float(np.abs(diff).mean()),rms=float(np.mean(diff**2)**.5),
  peak=float(np.abs(diff).max()),peakRadial=int(np.abs(diff).argmax()%181),peakAzimuth=int(np.abs(diff).argmax()//181),energy=doc['EnergyBalance'])
def full():
 crystal=base.parent/'crystal';source=base.parents[3]/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX'
 meta=read(crystal/'native-led.json')['cases']
 assert digest(source)==meta['led']['sha']
 q={}
 for case in ['original','edited','reopened']:
  path=base/('led-'+('fixed' if case=='original' else case)+'.json')
  if not path.exists():continue
  b=np.array(read(crystal/f'native-led-{case}.json'))
  doc=read(path)
  old=(base.parent/'led-total'/'led-fixed.json') if case=='original' else (crystal/f'led-{case}.json')
  assert doc['SourceSha256'].lower()==read(old)['SourceSha256'].lower()==meta['led']['sha']
  q[case]=dict(nativeRecord=meta['led'][case],strictRecord=meta['led-strict'][case],beforeSource=old.as_posix().split('2026-12-13/')[-1],before=compare(read(old),b),after=compare(doc,b),fileSha=digest(path))
 if 'reopened' in q:assert q['reopened']['fileSha']==q['edited']['fileSha']
 return q
if __name__=='__main__':
 result=dict(replay={case:{k:pair(d,case) for k,d in [('before',base/'before'),('after',base)]}for case in ['sample','sample2']},
             fixed=list(fixed()),full=full())
 (base/'summary.json').write_text(json.dumps(result,indent=2)+'\n')
 for q in result['fixed']:
  print(q['angle'],q['mode'],q['physicalError'],q['nativeDelta'],q['pixelsSumError'],q['fsumError'])
 for name,g in result['full'].items():print(name,g['after']['mae'],g['after']['peak'],g['after']['deltaW'])

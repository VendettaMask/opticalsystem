"""Diagnose sampling failures on the current release. Never modify the historical test jobs or their verdicts."""
from pathlib import Path
import csv, hashlib, json, subprocess, time
here=Path(__file__).resolve().parent
repo=here.parents[3]
run=repo/'artifacts/validation/accuracy-20261212'
folder=run/'fft-controls'
worker=repo/'tools/OpticalSystemDesign.ZemaxComparison/bin/Release/net10.0/OpticalSystemDesign.ZemaxComparison.dll'
def read(file):return json.loads(file.read_text(encoding='utf-8-sig'))
def sha(file):return hashlib.sha256(file.read_bytes()).hexdigest()
core=sha(worker.with_name('OpticalSystemDesign.Core.dll'))
assert core==read(run/'final-rays/identity.json')['coreSha256']
rows=[v for v in read(run/'study/results.json') if v['conclusion']=='Error' and v['key']=='MTF']
assert len(rows)==8
with (here/'study-95/fft-controls.csv').open('w',encoding='utf-8-sig',newline='') as stream:
    w=csv.writer(stream)
    w.writerow(['index','lens','config','pupil','maximumStepWaves','outcome','curves','seconds','coreSha256','dataSha256','maxCurveDeltaFromPreviousSuccess'])
    for v in rows:
        i=v['index']
        source=run/f'final-rays/analyses/{i:04}/request.json'
        prior=None
        for sampling in (64,128,256):
            job=read(source)
            req=job['request']
            assert req==read(run/f'study/analyses/{i:04}/request.json')['request']
            assert req['workbenchSettings']['Sampling']=='64'
            req['pupilSampling']=sampling
            req['workbenchSettings']['Sampling']=str(sampling)
            out=folder/f'{i:04}-{sampling}'
            out.mkdir(parents=True,exist_ok=True)
            job['outputDirectory']=str(out)
            request=out/'request.json'
            request.write_text(json.dumps(job,indent=2),encoding='utf8')
            start=time.perf_counter()
            subprocess.run(['dotnet',worker,'--workbench-worker',request],check=True,timeout=900)
            elapsed=time.perf_counter()-start
            data=read(out/'data.json')
            val=data['values']
            assert val['PupilSampling']==sampling
            delta=None
            if data['outcome']=='Success':
                points=[(pt['x'],pt['y']) for curve in data['seriesList'] for pt in curve['points']]
                assert points
                if prior and [x for x,_ in prior]==[x for x,_ in points]:
                    delta=max(abs(a-b) for (_,a),(_,b) in zip(prior,points,strict=True))
                prior=points
            w.writerow([i,v['lens'],v['configuration'],sampling,val.get('PupilPhaseSampling',{}).get('maximumStepWaves'),data['outcome'],
                        len(data['seriesList'] or []),elapsed,core,sha(out/'data.json'),delta])
            stream.flush()
            print(i,sampling,data['outcome'],flush=True)

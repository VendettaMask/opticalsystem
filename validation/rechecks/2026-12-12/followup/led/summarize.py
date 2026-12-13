"""Summarize fresh native data and independent shared-Core replay, preserving every ray."""
import csv, hashlib, json
from pathlib import Path
p=Path(__file__).resolve().parent
read=lambda n:json.loads((p/n).read_text(encoding='utf-8-sig'))
sha=lambda n:hashlib.sha256((p/n).read_bytes()).hexdigest()
ref=read('native-sweep.json'); core=read('core-current.json')
diagnostics=read('phase-analysis-after.json')
assert len(ref['captures'])==len(core)==160
source=Path(ref['sourceSha256'])
assert ref['samples']==32
rows=[]; summary=[]
for i in range(5):
    group=ref['captures'][i*32:(i+1)*32]
    cg=core[i*32:(i+1)*32]
    assert all(n['file']==c['file'] and n['step']==c['step'] for n,c in zip(group,cg,strict=True))
    errors=[]; deltas=[]; measured_ratio_errors=[]; phase_ratio_errors=[]; phase_norm_differences=[]
    for n,c in zip(group,cg,strict=True):
        diag=diagnostics[i]['rows'][n['step']]
        flights=n['segments'][1:]
        assert len(flights)==len(c['segments'])
        for sd in diag['segments']:
            measured_ratio_errors.append(abs(sd['measuredGainError']))
            phase_ratio_errors.append(abs(sd['phaseHypothesisError']))
            phase_norm_differences.append(sd['phaseModelDifference'])
            errors.append(sd['rawPower'])
        liveDelta=n['livePower']-c['power'];deltas.append(liveDelta)
        rows.append([i,n['angle'],n['step'],n['livePower'],n['segments'][-1]['intensity'],c['power'],liveDelta])
    summary.append(dict(file=group[0]['file'],angleDegrees=group[0]['angle'],steps=32,
        firstNativeLive=group[0]['livePower'],firstNativeZrd=group[0]['segments'][-1]['intensity'],
        firstCore= cg[0]['power'],firstAbsDifference=abs(group[0]['livePower']-cg[0]['power']),
        maxAbsNativeCorePower= max(map(abs,deltas)),signedMeanNativeCorePower=__import__('math').fsum(deltas)/32,
        nativeLiveVsZrdMax=max(abs(n['livePower']-n['segments'][-1]['intensity']) for n in group),
        maxNormalizedJonesPowerRatioError=max(measured_ratio_errors),
        maxIndependentPhasePowerRatioError=max(phase_ratio_errors),
        maxJonesVsPhaseRatioDifference=max(phase_norm_differences),
        maxRawSegmentPowerDifference=max(errors),maxPositionMm=diagnostics[i]['phaseScanMaxima']['position'],
        maxDirection=diagnostics[i]['phaseScanMaxima']['direction'],maxOpticalPathMm=diagnostics[i]['phaseScanMaxima']['opticalPath'],
        maxAccumulatedPhasePredictionResidual=diagnostics[i]['phaseScanMaxima']['propagationPhasePredictionResidual']))
with (p/'all-160.csv').open('w',encoding='utf-8-sig',newline='') as f:
    w=csv.writer(f);w.writerow(['control','angle_deg','phase_step','native_live_W','native_ZRD_last_segment_W','core_W','native_minus_core_W']);w.writerows(rows)
(p/'summary.json').write_text(json.dumps(dict(nativeSourceSha256=ref['sourceSha256'],baselineReferenceSha256=ref['referenceSha256'],
    freshNativeCaptureSha256=sha('native-sweep.json'),coreSha256=sha(Path('D:/Projects/opticalsystem/src/OpticalSystemDesign.App/bin/Release/net10.0/OpticalSystemDesign.Core.dll')),
    sampleCount=len(rows),stepsPerPath=32,originalGateWatts=1e-12,paths=summary),indent=2)+'\n',encoding='utf8')
print(json.dumps(summary,indent=2))

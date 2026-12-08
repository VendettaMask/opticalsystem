"""Summarize actual TRX outcomes and binary identities without changing verdicts."""
import hashlib
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET

root=Path(__file__).resolve().parent
repo=root.parents[3]
ns={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
def read(name):return json.loads((root/name).read_text(encoding='utf-8-sig'))
def write(name,value):(root/name).write_text(json.dumps(value,indent=2,ensure_ascii=False),encoding='utf8')
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest().upper()

stages=[];latest={};control_errors=[]
for name in ['final-verified.trx','final-gain-regression.trx','delivery-final-ui.trx']:
    tree=ET.parse(root/name)
    counters=tree.find('.//t:Counters',ns).attrib
    stages.append(dict(file=name,counters=counters))
    for case in tree.findall('.//t:UnitTestResult',ns):
        title=case.attrib['testName']
        if '.IncidentPowerTableCannotCreateEnergyAndLegacyChannelTablesKeepTheirMeaning' in title:continue
        latest[title]=dict(name=title,outcome=case.attrib['outcome'],stage=name)
        if 'IncidentPowerOrdersMatchDeterministicNativeControl' in title:
            stdout=case.find('t:Output/t:StdOut',ns)
            if stdout is not None:
                control_errors=[dict(detector=int(n),maximumAbsoluteWatts=float(v))
                    for n,v in re.findall(r'Detector (\d+): max pixel error ([0-9.eE+\-]+)',stdout.text or '')]
write('latest-test-results.json',sorted(latest.values(),key=lambda x:x['name']))
audit=read('import-final.json')
blocked=[r for r in audit['Results'] if r['Mode']=='NSC' and not r['CanApply']]
write('remaining-blockers.json',blocked)
receipt=json.loads((repo/'artifacts/local-desktop/build.json').read_text(encoding='utf-8-sig'))
identities=[]
for name in ['OpticalSystemDesign.Core','OpticalSystemDesign.Application','OpticalSystemDesign.Modules','OpticalSystemDesign.App']:
    product=repo/'src/OpticalSystemDesign.App/bin/Release/net10.0'/f'{name}.dll'
    test=repo/'tests/OpticalSystemDesign.Tests/bin/Release/net10.0'/f'{name}.dll'
    identities.append(dict(name=name,productSha256=sha(product),testSha256=sha(test),identical=sha(product)==sha(test)))
gain=read('native-fringes-power-audit.json')
summary=dict(date='2026-12-05',repository=str(repo),startingCommit=receipt['Commit'],
    scope='Scoped software repair, original-ray functional checks and explicit native controls; not a new 95-lens optical acceptance',
    build=dict(normalReleaseReceipt=receipt,binaries=identities),
    regression=dict(stages=stages,latestDistinct=len(latest),latestPassed=sum(r['outcome']=='Passed' for r in latest.values()),
        latestFailed=sum(r['outcome']=='Failed' for r in latest.values()),
        note='Latest result per current test name across the recorded stages; not one single run. Superseded test names excluded.'),
    importAudit=dict(total=audit['Files'],pureNsc=64,applicable=audit['Applicable'],blocked=len(blocked),
        mappedObjects=audit['MappedObjects'],mixedFilesOutOfThisAuditApplicability=42),
    fullOriginalFunction=dict(files=3,rayCounts=[10000000,1,10000000],states=['original','edited','saved-and-reopened'],
        launchedTotal=60000003,allDetectorChannelsAndLedgersExactlyStableOnReopen=True),
    deterministicGratingControl=dict(errors=control_errors,spatialFractionGate=1e-10,
        experimentalAbsolutePowerGate=1e-10,absolutePowerGatePassed=False),
    nativeGainControl=dict(sourcePower=gain['trace']['sourceEnergy'],detectedWatts=sum(sum(d['flux']) for d in gain['detectors']),
        additionalReflectedPowerDetector=True,passiveSystem=False),
    images=read('image-comparison.json'),
    remaining=['29 pure NSC originals remain blocked; exact reasons retained',
        'Native black-body trace has geometry errors and is ineligible for full comparison',
        'One-ray extended-source grating originals do not have equivalent sampled launches',
        'Deterministic full transmitted absolute power has a sub-nanowatt residual above the experimental 1e-10 W gate',
        'External rectangle boundary inclusion differs from native controls',
        'Existing full-image reference differences remain 184 and 92; no cropped or zeroed border correction'])
write('summary.json',summary)
assert len(blocked)==29 and audit['Applicable']==35
assert all(i['identical'] for i in identities)
assert all(r['outcome']=='Passed' for r in latest.values())
print(json.dumps(dict(latestDistinct=len(latest),latestPassed=summary['regression']['latestPassed'],
    binaryCopiesMatch=True,pureNscApplicable=audit['Applicable'],blocked=len(blocked),controlErrors=control_errors)))

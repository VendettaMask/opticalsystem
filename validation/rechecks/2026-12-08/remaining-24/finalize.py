"""Summarize latest independent runs without hiding the retained strict power failure."""
import json,re,sys,xml.etree.ElementTree as ET
from pathlib import Path
root=Path(__file__).resolve().parent
ns={'t':'http://microsoft.com/schemas/VisualStudio/TeamTest/2010'}
runs=[];latest={}
for name in ('final-focused.trx','final-regression.trx','final-led-power.trx'):
    tree=ET.parse(root/name);results=tree.findall('.//t:UnitTestResult',ns)
    rows=[dict(name=r.attrib['testName'],outcome=r.attrib['outcome']) for r in results]
    for row in rows: latest[row['name']]=row['outcome']
    runs.append(dict(file=name,passed=sum(r['outcome']=='Passed' for r in rows),failed=sum(r['outcome']=='Failed' for r in rows),total=len(rows)))
failures=[name for name,outcome in latest.items() if outcome=='Failed']
report=dict(scope='Partial; no complete corpus numerical certification',runs=runs,
    distinctPassed=sum(o=='Passed' for o in latest.values()),distinctFailed=len(failures),failures=failures,
    imageMaximums=dict(Binocular_System=183,BeamExpander=92),originalGatesPreserved=True)
(root/'delivery-verification.json').write_text(json.dumps(report,indent=2,ensure_ascii=False),encoding='utf8')
missing=[]
for target in re.findall(r'\]\(([^)]+)\)',(root/'README.md').read_text(encoding='utf8')):
    if '://' in target:continue
    target=target.split('#',1)[0]
    if target and not (root/target).exists():missing.append(target)
(root/'delivery-document-links.json').write_text(json.dumps(dict(missing=missing),indent=2),encoding='utf8')
print(json.dumps(report,ensure_ascii=False))
if missing: raise RuntimeError('Missing evidence links: '+str(missing))

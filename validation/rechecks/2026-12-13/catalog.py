"""Cross-check every source, offscreen picture and mixed-mode replay by relative path."""
import argparse, csv, io, json, hashlib, collections
from pathlib import Path
d=Path(__file__).resolve().parent
parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('--check',action='store_true',help='Check the frozen catalogue without writing it.')
args=parser.parse_args()
repo=d.parents[2]
def read(f):return json.loads((d/f).read_bytes())
audit=read('verification/nsc-import-audit.json')
pictures={r['File']:r for r in read('pictures/original-layout-catalog.json')}
mixed=read('verification/mixed-summary.json')
edits={r['file']:r for r in read('edit/results.json')}
assert set(edits)==set(pictures)
assert len(audit)==len({v['file'] for v in audit})==106
assert len(pictures)==64 and all(r['State']=='Passed' for r in pictures.values())
assert all(len(v)==42 for v in mixed.values())
rows=[]
for v in audit:
    file=v['file'].replace('\\','/')
    source=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'/file
    sha=hashlib.sha256(source.read_bytes()).hexdigest().upper()
    assert v['bytesPreserved']
    row=dict(file=file,sha256=sha,mode=v['mode'],objects=v['objects'],mapped=v['mapped'])
    if v['mode']=='SEQ':
        for stage in ('original','edited'):
            r=mixed[stage][file]
            assert r['passed'] and r['roundtrip']
            for k in ('shots','matchedHits','positionMm','direction','oplMm','faces'):row[stage+'_'+k]=r[k]
        row['state']='MixedRayPass'
    elif v['CanApply']:
        r=pictures[file]
        assert sha==r['SourceSha256'] and (d/'pictures'/r['Image']).is_file()
        e=edits[file]
        assert e['ok'] and e['SourceSha256']==sha and e['X']!=e['editedX']
        assert e['editedGeometry']==e['restoredGeometry'] and e['rays']==e['restoredRays'] and e['powers']==e['restoredPower']
        assert e['branches']==r['BranchCount'] and e['segments']==r['SegmentCount']
        row.update(state='GeometryOnly' if r['GeometryOnly'] else 'LayoutTraced',
            sourceRays=r['SavedLayoutSourceRays'],branches=r['BranchCount'],displayed=r['DisplayedBranchCount'],
            image='pictures/'+r['Image'],editObject=e['Name'],beforeX=e['X'],afterX=e['editedX'],reopened='Yes',
            geometryChanged=e['editedGeometry']!=e['originalGeometry'],editedBranches=e['editedBranches'],editedSegments=e['editedSegments'])
    else:
        row.update(state='Blocked',blockers=' / '.join(dict.fromkeys(b['Message'] for b in v['blocking'])))
    rows.append(row)
csv_buffer=io.StringIO(newline='')
out=csv.DictWriter(csv_buffer,fieldnames=list(dict.fromkeys(k for v in rows for k in v)))
out.writeheader()
out.writerows(rows)
lines=['# 106 份非序列相关样例','',
       '按原处方逐个核对源文件和离屏场景。下表中的分支数是原始布局结果，屏幕显示数单列。散射功率和全预算验证另见[本轮报告](README.md)。[编辑、撤销、重做、保存重开核验](edit/results.json)包含无光源的原件，后者不计为非零追迹。','',
       '[全表 CSV](catalog.csv) · [42 份混合模式原件及编辑后逐项数值](verification/mixed.md) · [本轮导入诊断](verification/remaining-ledger.md)','',
       '| 纯非序列文件 | 对象 | 布局光线 | 显示分支 / 总分支 | 离屏三维 |',
       '|---|---:|---:|---:|---|']
for item in rows:
    if 'image' not in item:continue
    desc='仅几何' if not item['sourceRays'] else '查看'
    lines.append('| {file} | {objects} | {sourceRays} | {displayed} / {branches} | ['.format(**item)+desc+']('+item['image']+') |')
markdown='\n'.join(lines)+'\n'
if args.check:
    assert list(csv.reader(io.StringIO(csv_buffer.getvalue())))==list(
        csv.reader((d/'catalog.csv').read_text(encoding='utf-8-sig').splitlines()))
    assert markdown==(d/'catalog.md').read_text(encoding='utf8')
else:
    (d/'catalog.csv').write_bytes(csv_buffer.getvalue().encode('utf-8-sig'))
    (d/'catalog.md').write_text(markdown,encoding='utf8')
print(collections.Counter(r['state'] for r in rows))

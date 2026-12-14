"""Build a local numerical report. No servers, network requests, reference edits or product dependencies."""
import argparse
import base64
import csv
import html
import json
import os
import zlib
from collections import Counter
from xml.etree import ElementTree
from pathlib import Path
from urllib.parse import quote

import numpy as np
from PIL import Image

root = Path(__file__).resolve().parent
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--capture', type=Path, help='Release PNGs to display as the current stage.')
parser.add_argument('--verification', type=Path, help='Verification JSON generated from the same capture.')
parser.add_argument('--output', type=Path)
args = parser.parse_args()
if bool(args.capture) != bool(args.verification):
    parser.error('--capture and --verification must be provided together')
output = args.output or ((args.capture or root)/'report.html')
prev = root.parent/'2026-12-12'
esc = html.escape


def rows(path):
    with (root/path).open(encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))


def read(path):
    return json.loads((root/path).read_bytes())


def pixel_array(path):
    with Image.open(path) as im:
        assert im.size == (640,480)
        return np.asarray(im.convert('RGB'),dtype='uint8')


def article(r):
    labels = {'MixedRayPass':'混合 · 逐条通过','LayoutTraced':'布局有光线','GeometryOnly':'原件无光源','Blocked':'阻断'}
    state = r['state']
    text = f'<summary><span class="{state}">{labels[state]}</span>{esc(r["file"])}</summary>'
    if state == 'MixedRayPass':
        text += '<table><tr><th>状态</th><th>命中 / 测试</th><th>位置差 mm</th><th>方向差</th><th>光程差 mm</th><th>面片数</th></tr>'
        for stage,label in [('original_','原件'),('edited_','编辑重开')]:
            metrics = ''.join(f'<td>{float(r[stage+key]):.5g}</td>' for key in ['positionMm','direction','oplMm'])
            text += f'<tr><td>{label}</td><td>{r[stage+"matchedHits"]} / {r[stage+"shots"]}</td>{metrics}<td>{r[stage+"faces"]}</td></tr>'
        text += '</table><p>最大差按测试光线统计。三维顶点已检查本地保存重开一致性。</p>'
    elif state == 'Blocked':
        text += '<ul>'+''.join('<li>'+esc(s)+'</li>' for s in r['blockers'].split(' / '))+'</ul>'
    else:
        text += f'<p>{r["objects"]} 个对象 · {r["sourceRays"]} 条原始布局光线 · 显示 {r["displayed"]} / {r["branches"]} 条分支</p>'
        text += f'<p>编辑 {esc(r["editObject"])} 的 X 坐标，从 {r["beforeX"]} 改到 {r["afterX"]}。撤销、重做和保存重开一致。编辑后 {r["editedBranches"]} 条布局分支，共 {r["editedSegments"]} 段。</p>'
        if r['geometryChanged']!='True':
            text += '<p>对象坐标已保存，但场景几何摘要未变。</p>'
        assert (root/r['image']).is_file()
        text += f'<a href="{r["image"]}"><img loading="lazy" src="{r["image"]}" alt="离屏三维布局"></a>'
    return f'<details data-state="{state}">{text}<small>SHA-256　{esc(r["sha256"])}</small></details>'


def seq_article(r):
    entries = [v for v in reviews if v['lens']==r['lens']]
    assert len(entries) == int(r['total'])
    state = 'Check' if any(int(r[k]) for k in ['Close','Difference','Error']) else 'Other'
    label = '有待核项' if state=='Check' else '其他记录'
    body = f'<summary><span class="{state}">{label}</span>{esc(r["lens"])}</summary>'
    body += f'<p>通过 {r["Pass"]} · 接近 {r["Close"]} · 差异 {r["Difference"]} · 错误 {r["Error"]} · 不可比 {r["Incomparable"]}</p>'
    if entries:
        body += '<table><tr><th>编号</th><th>配置</th><th>分析</th><th>原始判定</th><th>专项复核 · 最大绝对差</th></tr>'
        for v in entries:
            check = followup.get(v['index'])
            if v['directDec']=='Pass' and not check: continue
            body += '<tr>'+''.join('<td>'+esc(v[k])+'</td>' for k in ['index','configuration','key','directDec'])+'<td>'+(check or '—')+'</td></tr>'
        body += '</table>'
    return f'<details data-state="{state}">{body}</details>'


image_stages = [
    ('original','最初',prev/'accuracy/before'),
    ('dec12','12 月 12 日',prev/'followup/delivery'),
    ('firstRelease','首次投影',root/'seq/registration/previous'),
    ('preSpectrum','波长校正前',root/'seq/registration/pre-spectrum'),
    ('preEdge','边缘校正前',root/'edge-next/previous'),
    ('preAngle','上轮',root/'image-refine/before'),
    ('current','本轮',args.capture or root/'verification')
]


def pack_image(sample):
    name = sample['name']
    data=[]
    native = pixel_array(prev/'followup/native'/name/'source-x1.png')
    for stage,_,path in image_stages:
        product = pixel_array(path/(name+'.png'))
        delta = np.abs(product.astype(int)-native)
        stat = sample[stage]['full']
        assert delta.size==921600 and delta.max()==stat['max'] and delta.mean()==stat['mae']
        data.append(product)
    dx = np.abs(data[-1].astype(int)-native)
    old = np.abs(data[-2].astype(int)-native)
    assert sample['stepAudit']['smallerErrors']==np.count_nonzero(dx<old)
    assert sample['stepAudit']['largerErrors']==np.count_nonzero(dx>old)
    assert sample['stepAudit']['current']['pixelsAtLeast64']==np.count_nonzero(dx.max(axis=2)>=64)
    data.append(native)
    # Unmodified RGB octets bypass browser colour management in the pixel inspector.
    return base64.b64encode(zlib.compress(b''.join(im.tobytes() for im in data))).decode('ascii')


nsc=rows('catalog.csv')
states=Counter(r['state'] for r in nsc)
assert set(states)=={'MixedRayPass','LayoutTraced','GeometryOnly'} and states['LayoutTraced']+states['GeometryOnly']==64
states['Blocked']=0
followup={}
for r in rows('seq/geometry/huygens.csv'):
    if r['pupil']=='32' and r['newGate']=='True':
        followup[r['id']]=f'<a href="seq/geometry/HUYGENS.md">{float(r["oldMax"]):.4g} → {float(r["newMax"]):.4g}</a>'
for r in rows('seq/geometry/pencil.csv'):
    if r['id'] in {'944','946','948','950','953'} and r['sampling'] in {'32','64'}:
        followup[r['id']]=f'<a href="seq/geometry/PUPIL.md">{float(r["beforeMax"]):.4g} → {float(r["afterMax"]):.4g}</a>'
for r in rows('seq/geometry/errors.csv'):
    if r['mode']=='1':
        text=f'{r["fan"]} {float(r["beforeMax"]):.8g} → {float(r["afterMax"]):.8g} 波'
        followup[r['row']]=followup.get(r['row'],'')+f'<a href="seq/geometry/README.md">{text}</a><br>'
followup['125']='<a href="seq/geometry/PLATE.md">查看单边与居中定义</a>'
followup['954']='<a href="seq/phase-next/README.md">相对照度 0.006454 → 2.65e−13</a>'
for r in rows('seq/phase-focus/fans.csv'):
    if r['axis']=='S':
        followup[r['row']]=followup.get(r['row'],'')+f'<a href="seq/phase-focus/README.md">独立径向对照 {float(r["radialMax"]):.5g} 波</a>'
lenses=rows('seq/lenses.csv')
reviews=rows('../2026-12-12/accuracy/study-95/requests.csv')
for r in reviews:
    r['directDec']=r['conclusion']
assert (len(nsc),len(lenses),len(reviews))==(106,95,3024)
power_rows = []
for label, path, n in [('LED 逐段功率','comparison-led',5),('偏振分量和 960 个像元','comparison-components',20)]:
    values=read('led/'+path+'.json')
    assert len(values)==n
    def errors(key):
        return [max(v[key+'Error'],v.get(key+'PixelError',0)) for v in values]
    physical,comparison=errors('physical'),errors('comparison')
    power_rows.append(f'<tr><td>{label}</td><td>{max(physical):.5g} W</td><td>{max(comparison):.5g} W</td><td>{sum(e <= 1e-12 for e in comparison)} / {n}</td></tr>')
dual=read('led/csharp-dual.json')
assert dual['comparison']['all']['nativePass']==dual['physical']['all']['analyticPass']==128
assert dual['physical']['all']['nativePass']==60
payload = read((args.verification.resolve() if args.verification else root/'verification')/'full-verification.json')
for sample in payload['samples']:
    sample['raw']=pack_image(sample)
template=(root/'report-template.html').read_text(encoding='utf8')
def counters(path):
    totals=ElementTree.parse(root/path).find('.//{*}Counters').attrib
    assert totals['total']==totals['executed'] and int(totals['total'])==int(totals['passed'])+int(totals['failed'])
    return f'{int(totals["total"]):,} 项中 {totals["passed"]} 项通过，{totals["failed"]} 项失败'
for path in ['focus39.trx','focus41.trx','focus42.trx']:
    template=template.replace('<!--'+path+'-->',counters(path))
for key, val in dict(states,Executable=states['GeometryOnly']+states['LayoutTraced']).items():
    template=template.replace('<!--'+key+'-->', str(val))
doc=template.replace('<!--NSC-->',''.join(map(article,nsc))).replace('<!--SEQ-->',''.join(map(seq_article,lenses)))
doc=doc.replace('<!--POWER-->',''.join(power_rows))
doc=doc.replace('/*IMAGE_STAGES*/[]',json.dumps([(k,label) for k,label,_ in image_stages],ensure_ascii=False))
doc=doc.replace('/*SAMPLES*/[]',json.dumps(payload['samples'],separators=(',',':')))
assert doc.count('<details ')==201
if args.capture:
    doc=doc.replace('内部验证</small>','历史验证 / 当前 Release 图像复算</small>',1)
    doc=doc.replace('<div class="tools">','<p>图像使用当前 Release 复算。下方原件、回归计数和分析台账来自 12 月 13 日的历史验证。</p><div class="tools">',1)
if output.resolve().parent!=root:
    base=quote(Path(os.path.relpath(root,output.resolve().parent)).as_posix())+'/'
    doc=doc.replace('<title>',f'<base href="{base}">\n<title>',1)
output.write_text(doc,encoding='utf8')
print('report.html',len(doc),'characters, 201 files, 2 x',len(image_stages)+1,'x 921,600 colour samples')

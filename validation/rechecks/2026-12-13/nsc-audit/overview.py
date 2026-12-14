"""Render detector-level audit. Interrupted strict runs never acquire a numeric success."""
from inventory import *
from grids import extra
import argparse
import gzip
import os
import numpy as np

parser=argparse.ArgumentParser(description=__doc__)
parser.add_argument('--output',type=Path,default=base)
output=parser.parse_args().output
records=json.loads((output/'grid-analysis.json').read_text(encoding='utf8'))
ids=sorted(int(i)for i in records)
order=['original','repeat','edited','reopened']
states=['original','edited','reopened']
def read(i,prefix):
    with gzip.open(base/f'{prefix}-{i}.json.gz')as f:return json.load(f)
def fmt(n):return f'{n:.6g}'
def joined(values):return ' / '.join(values)
def link(path):return Path(os.path.relpath(path,output)).as_posix()
def max_comparable(row,key):
    return max((abs(d[key])for d in row['detectors'].values()if key in d),default=None)
def compare_repeat(rec,stage):
    errs=[]
    for j,d in rec['original']['detectors'].items():
        if 'unavailable' in stage['detectors'][j]:continue
        a,b=[np.asarray(rec[k]['detectors'][j]['pixels'])for k in order[:2]]
        assert a.shape==b.shape
        errs.append(abs(a-b).max())
    return max(errs,default=None)
ngood=sum(all(x['strictComplete'] for x in r['strict'].values())for r in records.values())
origgood=sum(r['strict']['original']['strictComplete']for r in records.values())
budget=sum(r['nominal']for r in records.values())
missing=sorted(set(extra)-set(ids))
out=['# 非序列整面补测','',
    f'{len(ids)} 份已配对，每个状态本地发射 {budget:,} 条，共 {budget*3:,} 条。原生原件完整且无死光 {origgood} 份，原件、复跑、编辑和重开四轮均完整且无死光 {ngood} 份。两项统计仅检查追迹完成度，数值误差单列。']
if missing:out.append('尚未配对 '+', '.join(map(str,missing)))
out+=['','## 运行及几何检查','',
    '原生四位状态从左至右为原件、复跑、编辑、重开。✓ 表示工具正常完成、进度 100 且死光为零。× 保留原始中止或死光读数。所有已配对的本地编辑均通过撤销、重做、保存和重开校验，编辑与重开后的三维摘要、分支摘要及逐格读数一致。场景覆盖按可见、非空对象的三维面片检查。命中表示探测记录数，透射探测面可重复计数。两项异常数按原件、编辑、重开排列。','',
    '|编号|文件|发射数|编辑对象|可见缺失数|原件命中|最大段数终止|几何错误终止|原生状态|',
    '|---:|---|---:|---:|---:|---:|---|---|---|']
for i in ids:
    r=records[str(i)];s=r['strict']
    assert r['localEditAndReopenEqual']
    status=''.join('✓' if s[k]['strictComplete'] else '×' for k in order)
    hits=sum(d['hitsLocal']for d in s['original']['detectors'].values())
    def term(label):return joined(str(s[k]['local']['termination'].get(label,0))for k in states)
    out.append(f"|{i}|{Path(r['file']).name}|{r['nominal']}|{r['editObjective']}|{len(r['missingVisibleNonNullMeshes'])}|{hits}|{term('MaximumSegments')}|{term('GeometryError')}|{status}|")
out+=['','## 原始严格运行的数值差','',
     '各格为同文件各检测面取最大值。功率列是单检测面总量绝对差，MAE 和峰值按该面所有单元计算。三元组依次是原件、编辑、重开。复跑峰值用于估计独立运行的抽样差。中止或死光阶段记 —。各本地读数使用的程序集散列见 JSON。'
     f'另见 [点源复验]({link(base/"point-results.json")}) 和 [IES 复验]({link(base.parent/"ies-next/summary.json")})。','']
for key in ['strict','diagnostic']:
    if key=='diagnostic':
        out+=['','## 单独允许继续后的诊断','',
        '以下仅用于诊断的补充轮次使用原生 IgnoreErrors。四个死光读数依次对应原件、复跑、编辑、重开。与严格轮次分别保存，不能用于覆盖严格运行失败。','']
    header='|编号|单位|单面功率差|单面 MAE|单像元最大差|原生复跑峰值|'
    out.extend([header+('四轮死光读数|'if key=='diagnostic'else''),'|---:|---|---|---|---|---:|'+('---|'if key=='diagnostic'else'')])
    for i in ids:
        r=records[str(i)];s=r[key]
        if not s:continue
        def valid(k):return s[k]['strictComplete']if key=='strict'else s[k]['native']['success']and s[k]['native']['progress']==100
        def format_or_missing(value):return fmt(value) if value is not None else '—'
        def tupled(field):return joined(format_or_missing(max_comparable(s[k],field))if valid(k)else'—'for k in states)
        diff='—'
        if valid('original')and valid('repeat'):
            diff=format_or_missing(compare_repeat(read(i,'native'if key=='strict'else'continued'),s['original']))
        detail=joined(fmt(s[k]['native']['dead'])for k in order)+'|' if key=='diagnostic'else''
        out.append(f"|{i}|{r['unit']}|{tupled('difference')}|{tupled('mae')}|{tupled('peak')}|{diff}|{detail}")
out+=['','彩色探测器的历史原生通道缺少可核实的单位时，JSON 保留原始读数及本地 W、lm 两个总量。表和 CSV 仅比较单位可核对的读数。各阶段死光值、截止量、终止分布、分支数和段数见 [JSON](grid-analysis.json)。各探测面带符号的总量差、最大差行列坐标及大于 1e−12 W 的像元数见 [CSV](grid-detectors.csv)。原生严重中止时 CSV 仍保留部分数据用于排查，不能直接拿它们判定数值误差。']
(output/'grid-summary.md').write_text('\n'.join(out)+'\n',encoding='utf8')


"""Keep interim analysis results and the final program's ray recheck separate."""
import collections, csv, hashlib, json, shutil
from pathlib import Path
here=Path(__file__).resolve().parent
repo=here.parents[3]
src=repo/'artifacts/validation/accuracy-20261212'
run=src/'study'
final=src/'final-rays'
dest=here/'study-95'
dest.mkdir(exist_ok=True)
def read(path):return json.loads(path.read_text(encoding='utf-8-sig'))
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
app=repo/'src/OpticalSystemDesign.App/bin/Release/net10.0'
assert sha(app/'OpticalSystemDesign.Core.dll')==read(final/'identity.json')['coreSha256']
assert read(final/'identity.json')['policySha256']==read(run/'identity.json')['policySha256']
for folder,prefix in ((final,'final-'),(run,'interim-')):
    for filename in ('identity','models','ray-results','ray-summary'):
        shutil.copyfile(folder/(filename+'.json'),dest/(prefix+filename+'.json'))
assert [m['sourceSha256'] for m in read(final/'models.json')]==[m['sourceSha256'] for m in read(run/'models.json')]
rows=read(run/'rows.json')
assert len(rows)==3024
timing={}
for row in rows:
    if not row['job']: continue
    path=Path(row['job']).parent/'execution.json'
    if not path.exists():continue
    r=read(path)
    assert r['index']==row['index'] and r['coreSha256']==read(run/'identity.json')['coreSha256']
    timing[row['index']]=r
print('Interim completed requests',len(timing))
print('Final fixed rays',read(final/'ray-summary.json'))
if not (run/'summary.json').exists():raise SystemExit(0)
assert len(timing)==2904
results=read(run/'results.json')
lenses=read(run/'lens-results.json')
comparebin=src/'compare-tool'
original=read(run/'identity.json')
comparison={Path(t['path']).name:sha(comparebin/Path(t['path']).name) for t in original['assemblies']}
for t in original['assemblies']:
    name=Path(t['path']).name
    if name!='OpticalSystemDesign.ZemaxComparison.dll':
        assert comparison[name]==t['sha256']
assert sha(comparebin/'comparison-settings.json')==original['policySha256']
comparison['comparison-settings.json']=original['policySha256']
comparison['results.json']=sha(run/'results.json')
(dest/'comparator-sha256.json').write_text(json.dumps(comparison,indent=2)+'\n',encoding='utf8')
assert len(lenses)==95 and len(results)==3024
assert not any('TypeInitializationException' in (r.get('error') or '') for r in results)
assert all(v['coreSha256']==read(run/'identity.json')['coreSha256'] for v in results)
assert len({v['index'] for v in results})==3024
assert len({v['lens'] for v in lenses})==95
assert {v['lens'] for v in results}=={v['lens'] for v in lenses if v['total']}
assert {v['lens'] for v in lenses if not v['total']}=={'Miscellaneous/Apochromat_prism.zmx','Miscellaneous/Elliptical reflector 320 degree light cone .zmx'}
assert len({v['lens'] for v in results if v['index'] in timing})==90
for file in ('summary.json','lens-results.json','request-mapping.json'):
    shutil.copyfile(run/file,dest/file)
with (dest/'metrics.csv').open('w',encoding='utf-8-sig',newline='') as stream:
    writer=csv.writer(stream)
    fields=('id','unit','count','conclusion','maxAbsolute','meanAbsolute','rmse','nrmse','maxRelative','coverage','worstX','worstY')
    writer.writerow(['index','lens','configuration','scope','key',*fields])
    for v in results:
        for m in v['metrics']:
            writer.writerow([v[k] for k in ('index','lens','configuration','scope','key')]+[m.get(k) for k in fields])
with (dest/'requests.csv').open('w',encoding='utf-8-sig',newline='') as stream:
    writer=csv.writer(stream)
    writer.writerow(['index','lens','configuration','scope','key','conclusion','reason','executionExit','seconds','requestFingerprint','diagnostic'])
    for v in results:
        t=timing.get(v['index'],{})
        writer.writerow([v[k] for k in ('index','lens','configuration','scope','key','conclusion','reason')]+
                        [t.get('exitCode'),t.get('seconds'),v.get('requestFingerprint'),(v.get('error') or '').split('\n')[0].strip()])
summary=read(run/'summary.json')
assert collections.Counter(r['conclusion'] for r in results)==summary['counts']
print(summary)
metrics=list(summary['counts'])
ray=read(final/'ray-results.json')
totals=collections.Counter(r['conclusion'] for r in ray)
assert totals==read(final/'ray-summary.json')['counts']
assert not (set(totals)-{'Pass','Incomparable'})
exits=collections.Counter(t['exitCode'] for t in timing.values())
print('Exit codes',exits)
print('Metrics',sum(len(v['metrics']) for v in results))
print('Rays by lens',collections.Counter(tuple(sorted(set(r['conclusion'] for r in ray if r['lens']==lens['lens']))) for lens in lenses))
lines=['# 95 份示例的分析与固定光线复查','',
       '分析列是本轮中途冻结的程序与 OpticStudio 2026 R1 历史采集的对照，未复核参考收敛性。固定光线列使用最终 Release 程序的 Core。两轮都重新导入全部示例并校验输入哈希。各列计数按请求或光线组统计，不能当作整份镜头通过。','',
       '[分析批次身份](interim-identity.json) · [比较器与结果哈希](comparator-sha256.json) · [每项判定与耗时](requests.csv) · [原始汇总](summary.json) · [最终光线批次身份](final-identity.json) · [逐组实测](final-ray-results.json)','',
       '分析共 '+str(len(results))+' 项，'+ '，'.join(f'{k} {v}' for k,v in summary['counts'].items())+f"。固定光线有 {totals['Pass']} 组通过、{totals['Incomparable']} 组不可比。仅 Pass 计入通过。",'',
       '95 份均已导入。历史分析表只有 93 份有行，90 份有可执行请求。第 28、35 份没有分析行。第 2、19、76 份只有不可执行的历史行。固定光线记录覆盖 92 份，第 2、28、35 份无记录。表中 0 / 0 表示没有记录。扩束镜的图像模拟有独立的全幅对照，不填入本表。','',
       '8 个 Error 均为 64×64 FFT MTF 采样的相邻有效点相位步长超过 0.5 波，软件返回不可用。保留本次请求的指定采样和不可用诊断，不以别的采样结果抵消。','',
       '[各项最大误差、单位、覆盖率及误差位置](metrics.csv)按请求编号关联，每个物理量单列。未得到有效指标的项目见请求表的原因及进程退出码。','',
       '2,904 项有可执行请求。Grid GRIN 的第 499、502 项因超时未得到有效结果，详见[第 499 项处置](../timeout-0499.json)与[后续运行](../95-resumed.log)。即使原生读取本身有问题，这两项执行也不计为成功。比较工具补登记了 19 种分析的原生身份，未给缺少适配器的分析增加通过判定。旧版和新版使用相同的原始数据、计算库和比较配置。','',
       '## 按分析统计','',
       '|分析|'+'|'.join(metrics)+'|','|---|'+'---:|'*len(metrics)]
for key in sorted(set(v['key'] for v in results)):
    counts=collections.Counter(v['conclusion'] for v in results if v['key']==key)
    lines.append('|'+key+'|'+'|'.join(str(counts[k]) for k in metrics)+'|')
lines+=['','## 按文件统计','',
       '|序号|文件|'+'|'.join(metrics)+'|固定光线通过 / 不可比|','|---:|---|'+'---:|'*(len(metrics)+1)]
for lens in lenses:
    counters=collections.Counter(r['conclusion'] for r in ray if r['lens']==lens['lens'])
    assert sum(lens['counts'].values())==lens['total'] and not lens.get('importError')
    lines.append('|'+str(lens['index'])+'|'+lens['lens']+'|'+'|'.join(str(lens['counts'].get(k,0)) for k in metrics)+
                 f"|{counters['Pass']} / {counters['Incomparable']}|")
(dest/'README.md').write_text('\n'.join(lines)+'\n',encoding='utf8')

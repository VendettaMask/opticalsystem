"""Audit original bytes, inverse rays, and STAROPT round trips without suppressing failures."""
from pathlib import Path
import json
from collections import Counter
root = Path(__file__).resolve().parent
def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))
def write(name, data):
    (root/name).write_text(json.dumps(data, indent=2, ensure_ascii=False), encoding="utf-8")
def table(name, lines):
    (root/name).write_text("\n".join(lines)+"\n", encoding="utf-8")

audit = read(root/"nsc-import-audit.json")
assert len(audit)==len({r["file"] for r in audit})==106 and all("mode" in r for r in audit)
blocked=[r for r in audit if r["mode"]=="NSC" and not r["CanApply"]]
write("remaining-ledger.json",blocked)
lines=["# 纯非序列文件执行阻断", "", "按文件列出全部未映射的有效设置及其他阻断。重复消息在表中只列一次，原始记录保留在 [导入清单](nsc-import-audit.json)。", "",
       "| 文件 | 阻断 |","| --- | --- |"]
if not blocked:
    lines=["# 纯非序列文件导入诊断", "", "本机 64 份纯非序列原件均可导入。导入阻断为零，独立数值验收另记。", "",
        "[完整导入清单](nsc-import-audit.json) · [本轮 6 份完整分析](blocked.md) · [逐件检查](../catalog.md)"]
for row in blocked:
    messages=list(dict.fromkeys(v["Message"] for v in row["blocking"]))
    lines.append("| `"+row["file"].replace("\\","/")+"` | "+"<br>".join(messages).replace("|","／")+" |")
table("remaining-ledger.md",lines)
counts=dict(originals=len(audit),modes=Counter(r["mode"] for r in audit),
    executable=sum(r["mode"]=="NSC" and r["CanApply"] for r in audit),blocked=len(blocked),
    originalBytesPreserved=all(r["bytesPreserved"] for r in audit))
print(counts)
write("import-count.json",counts)

keys=("positionMm","direction","oplMm")
def evaluate(row, native):
    if "error" in row:
        return dict(error=row["error"],passed=False)
    rays=row["rays"]
    assert len(rays)==len(native["rows"])
    match=[q for q in rays if q["localHit"] and q["zemaxHit"]]
    mismatches=sum(q["localHit"]!=q["zemaxHit"] for q in rays)
    reopen=all(q["reopenIdentical"] for q in rays)
    v=[max((q[k] for q in match),default=None) for k in keys]
    passed=bool(match) and not mismatches and reopen and row["faceCount"]>0 and all(e<=lim for e,lim in zip(v,(1e-7,1e-9,1e-7)))
    return dict(shots=len(rays),matchedHits=len(match),hitMismatches=mismatches,roundtrip=reopen,faces=row["faceCount"],
                **dict(zip(keys,v)),passed=passed)
groups={}
for stage,suffix in (("original",""),("edited","-edited")):
    native=read(root.parents[1]/"2026-11-29"/"mixed-ports"/("zemax"+suffix+".json"))
    results=read(root/("mixed"+suffix+".json"))
    assert native.keys()==results.keys() and len(native)==42
    groups[stage]={f:evaluate(results[f],v) for f,v in native.items()}
    data=list(groups[stage].values())
    print(stage,sum(t["passed"] for t in data),sum(t.get("shots",0) for t in data),
          [max((q[k] for q in data if q.get(k)!=None),default=None) for k in keys])
write("mixed-summary.json",groups)
lines=["# 混合模式原件与编辑后整机复测", "",
       "两列分别列出像面位置差（mm）、方向余弦向量差、光程差（mm）。限值依次为 1e-7、1e-9、1e-7。每条光线还须命中状态一致，每个文件至少有一条双方命中，保存重开和内嵌源重建都要还原追迹结果与各配置三维顶点。",
       "", "使用 [原始及编辑后 Zemax 捕获](../../2026-11-29/mixed-ports/README.md)。三维顶点检查只衡量本地往返一致性。详见 [逐文件汇总](mixed-summary.json)、[原件](mixed.json)、[编辑后](mixed-edited.json)。", "",
       "| 文件 | 原／改光线数 | 原件三项最大误差 | 编辑重开三项最大误差 | 结论 |","|---|---:|---|---|---|"]
def errors(s):
    if not s.get("matchedHits"):return s.get("error","无共同命中")
    return " / ".join(format(s[k],".6g") for k in keys)
for f,a in groups["original"].items():
    b=groups["edited"][f]
    status="通过" if a["passed"] and b["passed"] else "未通过"
    lines.append(f"| {f} | {a.get('shots',0)} / {b.get('shots',0)} | {errors(a)} | {errors(b)} | {status} |")
table("mixed.md",lines)
assert counts["originalBytesPreserved"] and all(r["passed"] for group in groups.values() for r in group.values())

using System.Text.Json;
using OpticalSystemDesign.MicroOptics;

static class Report
{
    internal static void Write(MicroOpticsExamples.Model[] models, List<string> comparison)
    {
        // Embed the C# curves for context. Reference samples come only from the imported CSVs.
        var curves = new Dictionary<string, double?[][]>();
        foreach (var model in models)
        foreach (string solver in new[] { "Rcwa", "Fdtd", "fine-Fdtd" })
        {
            var key = $"{model.Id}-{solver}";
            if (solver == "fine-Fdtd" && !comparison.Any(r => r.StartsWith($"{model.Id},Meep-fine,"))) continue;
            curves[key] = File.ReadLines(key + ".csv").Select(line =>
            {
                var p = line.Split(',');
                bool ok = bool.Parse(p[3]);
                return new double?[] { double.Parse(p[0]), ok ? double.Parse(p[1]) : null, ok ? double.Parse(p[2]) : null };
            }).ToArray();
        }
        var data = new { curves, rows = comparison.Skip(1), names = models.ToDictionary(m => m.Id, m => m.Scene.Name) };
        File.WriteAllText("spectra.html", Template.Replace("__DATA__", JsonSerializer.Serialize(data)));
    }

    internal const string Template = """
<!doctype html>
<html lang="zh-CN"><head><meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>微纳光学 · 光谱对照</title>
<style>
*{box-sizing:border-box}body{margin:0;background:#f3f6f9;color:#132d42;font:15px/1.55 system-ui,"Microsoft YaHei",sans-serif;font-variant-numeric:tabular-nums}
main{width:min(1130px,96%);margin:24px auto}h1{font-size:25px;margin:0 0 6px;letter-spacing:.04em}
header,.row,nav,.legend{display:flex;align-items:center;flex-wrap:wrap;gap:12px}header{justify-content:space-between;margin:0 5px 15px}
small,.note{font-size:13px;color:#536b80}.paper{background:white;border-radius:15px;border:1px solid #dae3eb;overflow:hidden}
nav{background:#112f45;color:#d8eef7;padding:18px 23px}label{display:flex;align-items:center;gap:10px}select,button{color:#132d42;font:inherit;background:white;border-radius:7px;border:1px solid #c1d2df;cursor:pointer;padding:7px 12px;max-width:100%}
button[aria-pressed=true]{background:#bceee3;border-color:#bceee3;font-weight:700}.toggle{margin-left:auto;display:flex;gap:6px}
.metrics{display:grid;grid-template-columns:repeat(3,1fr);border-bottom:1px solid #e5ecf2;padding:15px 0}
.metrics section{padding-left:23px}.metrics section+section{border-left:1px solid #dde6ed}
strong{font-size:23px;display:block}strong span{font-size:14px;font-weight:500}
.legend{padding:16px 23px 0;font-size:14px;gap:20px}.line{display:inline-block;width:24px;height:3px;vertical-align:middle;margin-right:6px;background:#1362ce}
.ref{color:#ae4906}.legend small{margin-left:auto}svg{width:100%;display:block;touch-action:pan-y}svg text{font:13px system-ui,"Microsoft YaHei";fill:#506981}
.row{padding:14px 24px;background:#f5f9fc;border-top:1px solid #dae4eb;justify-content:space-between}output{display:flex;flex-wrap:wrap;gap:18px;font-size:14px}input{width:230px;accent-color:#115dce}
.note{margin:12px 4px}table{width:100%;border-collapse:collapse;text-align:right;font-size:14px}td,th{padding:9px 12px;border-bottom:1px solid #e4eaf0}th{background:#f7fafc;color:#486478}td:first-child,th:first-child{text-align:left}tbody tr:hover{background:#eef6fc}td button{padding:2px;color:#1257a9;border:0;background:transparent;text-align:left}
h2{margin:25px 4px 10px;font-size:18px}.scroll{overflow:auto}#notice{color:#9a4a0a}
@media(max-width:700px){main{width:96%;margin:10px auto}nav,.legend,.row{padding:12px}.toggle{margin-left:0}.metrics section{padding:0 6px}strong{font-size:16px}strong span,small{font-size:11px}svg{min-width:640px}table{white-space:nowrap}label{width:100%}select{max-width:80%}}
</style></head>
<body><main>
<header><div><h1>微纳光学 · 光谱对照</h1><small>Optical System Design　/　C# 计算与独立参考结果</small></div><small>正入射　·　双偏振功率平均　·　450–750 nm</small></header>
<div class="paper">
<nav><label>模型<select id="model"></select></label><label>对照<select id="series"></select></label>
<div class="toggle"><button id="t" aria-pressed="true">透射率 T</button><button id="r" aria-pressed="false">反射率 R</button></div></nav>
<div class="metrics"><section><small>有效对照点</small><strong id="count"></strong></section><section><small>平均绝对差 · 百分点</small><strong id="avg"></strong></section><section><small>最大绝对差 · 百分点</small><strong id="peak"></strong></section></div>
<div class="legend"><span><i class="line"></i><b id="product"></b></span><span class="ref" id="reference"></span><small>移动光标或拖动滑块查看数值</small></div>
<div class="scroll"><svg id="chart" viewBox="0 0 1000 435" role="img" aria-label="光谱及逐点绝对差"></svg></div>
<div class="row"><output id="cursor"></output><input type="range" id="wl" aria-label="对照波长"></div></div>
<div class="note" id="notice"></div>
<div class="note">C# 曲线按 1 nm 采样，未通过筛查的波长留空。S4 同步计算全部 301 点。Meep 每隔 50 nm 计算一个波长，仅标出计算点。误差轴随当前模型变化，百分比相减得到百分点。</div>
<h2>全部模型的基准结果</h2><div class="paper scroll"><table><thead><tr><th>模型</th><th>参考程序</th><th>有效点</th><th>平均差 · 百分点</th><th>最大差 · 百分点</th><th>峰值波长</th></tr></thead><tbody id="list"></tbody></table></div>
<div class="note">点击模型名称查看对应曲线。表中统计均用绝对差。基准采用模型自带阶数和 20 nm 网格。光栅的截断方式对照、25 阶参考和两种圆柱结构的 10 nm 复算可在上方切换。</div>
</main>
<script>
const {names,curves,rows}=__DATA__;
const el=id=>document.getElementById(id),m=el('model'),s=el('series'),svg=el('chart'),wl=el('wl');
const sets={'Meep':'Meep · 20 nm','Meep-fine':'Meep · 10 nm','S4':'S4 · 默认设置','S4-matched':'S4 · 等宽条带单元','S4-n25':'S4 · 25 阶参考'};
const groups={};for(const r of rows){const [id,ref,w,t,h,a,b,d,e,status]=r.split(',');(groups[id]??={})[ref]??=[];groups[id][ref].push({w:+w,v:[+t,+h],u:[+a,+b],diff:[100*d,100*e],status})}
let metric=0,points=[];
const fmt=x=>x===0?'0':x<.0001?x.toExponential(2):x.toFixed(4);
function stats(p){const ok=p.filter(x=>x.status==='compared'),pk=ok.length?ok.reduce((a,b)=>a.diff[metric]>b.diff[metric]?a:b):p[0];return {ok,pk,mean:ok.reduce((a,b)=>a+b.diff[metric],0)/ok.length}}
const X=w=>64+910*(w-450)/300,Y=v=>249-218*v;
function read(){const p=points[+wl.value];el('trail').setAttribute('transform','translate('+X(p.w)+',0)');
const f=v=>Number.isFinite(v)?(100*v).toFixed(4)+'%':'—';
el('cursor').innerHTML='<b>'+p.w+' nm</b><span>C#　'+f(p.v[metric])+'</span><span>参考　'+f(p.u[metric])+'</span><b>'+(p.status==='compared'?'相差 '+fmt(p.diff[metric])+' 个百分点':'已排除 · 原始读数')+'</b>'}
function select(id,ref){m.value=id;s.replaceChildren();for(const key in sets)if(groups[id][key])s.add(new Option(sets[key],key));if(groups[id][ref])s.value=ref;draw()}
function draw(){
const id=m.value,ref=s.value,s4=ref.startsWith('S4'),c=curves[id+'-'+(s4?'Rcwa':ref==='Meep'?'Fdtd':'fine-Fdtd')];
points=groups[id][ref];const {ok,pk,mean}=stats(points),top=Math.max(1e-9,pk.diff[metric]*1.1),Z=x=>395-89*x/top;
el('count').textContent=ok.length+' / '+points.length;el('avg').textContent=fmt(mean);
el('peak').innerHTML=fmt(pk.diff[metric])+' <span>＠ '+pk.w+' nm</span>';
if(!ok.length){el('avg').textContent=el('peak').textContent='—'}
el('product').textContent='C# '+(s4?'RCWA':'FDTD');el('reference').textContent=(s4?'┅ ':'● ')+sets[ref];
el('notice').textContent=points.filter(o=>o.status!=='compared').map(p=>p.w+' nm 已排除，'+({'reference-power':'参考程序单偏振功率越界','product-unresolved':'C# 未通过筛查','nonfinite':'存在非有限值'})[p.status]).join('。');
el('t').setAttribute('aria-pressed',metric===0);el('r').setAttribute('aria-pressed',metric===1);
let h='';function line(x,y,u,v,style='stroke="#dde7ef"'){h+='<path d="M'+x+' '+y+'L'+u+' '+v+'" '+style+'/>'}
function label(x,y,t,pos='end'){h+='<text x="'+x+'" y="'+y+'" text-anchor="'+pos+'">'+t+'</text>'}
for(let i=0;i<=4;i++){line(64,Y(i/4),974,Y(i/4));label(54,Y(i/4)+5,i*25+'%')}
for(let w=450;w<=750;w+=50){line(X(w),31,X(w),249);line(X(w),306,X(w),395);label(X(w),416,w,'middle')}
for(const v of [0,.5,1]){line(64,Z(v*top),974,Z(v*top));label(57,Z(v*top)+4,fmt(v*top))}
label(64,18,metric?'反射率 R':'透射率 T','start');label(64,286,'绝对差（百分点）','start');label(520,433,'波长（nm）','middle');
function path(data,color,dash){let d='',move=true;for(const [w,v] of data){if(v===null||!Number.isFinite(v)){move=true;continue}d+=(move?'M':'L')+X(w).toFixed(2)+' '+v.toFixed(3)+' ';move=false}
h+='<path d="'+d+'" fill="none" stroke="'+color+'" stroke-width="2.3" stroke-linejoin="round" stroke-dasharray="'+dash+'"/>'}
path(c.map(q=>[q[0],q[1+metric]===null?null:Y(q[1+metric])]),'#1362ce','none');
if(s4){path(points.map(p=>[p.w,Y(p.u[metric])]),'#dd6610','6 4');path(points.map(p=>[p.w,p.status==='compared'?Z(p.diff[metric]):null]),'#167f72','none')}
else for(const p of points){
const x=X(p.w),valid=p.status==='compared',y=Y(p.u[metric]);
if(valid){line(x,Z(0),x,Z(p.diff[metric]),'stroke="#178574" stroke-width="6"');h+='<circle cx="'+x+'" cy="'+y+'" r="5" stroke="#fff" stroke-width="1.5" fill="#d95506"/>'}
else label(x,382,'×','middle')}
svg.innerHTML=h+'<g id="trail"><path d="M0 29V250 M0 304V395" stroke="#142f47" stroke-dasharray="4 4"/></g>';
wl.min=0;wl.max=points.length-1;wl.value=points.indexOf(pk);read();
const list=el('list');list.replaceChildren();
for(const name in groups)for(const type of ['S4','Meep']){
 const p=groups[name][type];if(!p)continue;const z=stats(p),tr=document.createElement('tr');
 const btn=document.createElement('button');btn.textContent=names[name];btn.onclick=()=>{select(name,type);window.scrollTo({top:0,behavior:'smooth'})};
 tr.insertCell().append(btn);for(const a of [type,z.ok.length+'/'+p.length,...(z.ok.length?[fmt(z.mean),fmt(z.pk.diff[metric]),z.pk.w+' nm']:['—','—','—'])])tr.insertCell().textContent=a;
 list.append(tr)}
}
svg.onpointermove=e=>{const q=svg.getBoundingClientRect(),t=((e.clientX-q.left)*1000/q.width-64)/910;wl.value=Math.round(t*(points.length-1));read()};
wl.oninput=read;el('t').onclick=()=>{metric=0;draw()};el('r').onclick=()=>{metric=1;draw()};
m.onchange=()=>select(m.value,s.value);s.onchange=draw;for(const id in names)m.add(new Option(names[id],id));select('pillars','Meep');
</script></body></html>
""";
}

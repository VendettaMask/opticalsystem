import fs from 'node:fs';
import assert from 'node:assert/strict';
import path from 'node:path';
const [root,prev,orig,sens]=process.argv.slice(2);
const read=(f,h=1)=>fs.readFileSync(f,'utf8').replace(/^\uFEFF/,'').trim().split(/\r?\n/).slice(h).map(l=>l.split(',').map(x=>x.replaceAll('"','')));
const write=(f,s)=>fs.writeFileSync(path.join(root,f),s+'\n');
const table=(f,rows)=>write(f,rows.map(row=>row.join(',')).join('\n'));
const mean=a=>a.reduce((s,x)=>s+x,0)/a.length;
const q=(s,p)=>{let i=(s.length-1)*p;return s[Math.floor(i)]+(i-Math.floor(i))*(s[Math.ceil(i)]-s[Math.floor(i)])};
const sort=a=>[...a].sort((x,y)=>x-y);
const pass=(a,t=50)=>a.filter(x=>x<=t).length;
const st=a=>{let m=mean(a),s=sort(a);return {n:a.length,mean:m,sd:Math.sqrt(mean(a.map(y=>(y-m)**2))),p05:q(s,.05),p50:q(s,.5),p90:q(s,.9),p95:q(s,.95),p99:q(s,.99),min:s[0],max:s.at(-1),pass:pass(a),yield:pass(a)*100/a.length}};
const error=d=>{let a=d.map(Math.abs),s=sort(a);return {n:a.length,mean:mean(d),mae:mean(a),rmse:Math.sqrt(mean(a.map(y=>y*y))),median:q(s,.5),p95:q(s,.95),max:s.at(-1),imax:a.indexOf(s.at(-1))+1,below1e4:pass(a,.0001),below1e3:pass(a,.001),below1:pass(a,1)}};
function paired(replay,source,n){
 let v=read(source+'/values.csv',0),r=read(root+'/'+replay);
 assert.equal(v.length,n);assert.equal(r.length,n);
 r.forEach((row,i)=>{
   let [id,z,l,d,g,h,j]=row.slice(0,7).map(Number);
   assert.equal(id,i+1);assert(Math.abs(z-(+v[i][0])*1e4)<1e-10);
   assert(Math.abs(g-(+v[i][1])*10)<1e-10);
   assert(Math.abs(l-z-d)<1e-11&&Math.abs((h-g)*1e3-j)<1e-10);
   assert.equal(row[7].toLowerCase(),String(z<=50));assert.equal(row[8].toLowerCase(),String(l<=50));assert.equal(row[9].toLowerCase(),String((z<=50)===(l<=50)));assert(Number.isFinite(+row[10]));
 });
 let a=r.map(row=>row.map(Number)),z=a.map(v=>v[1]),l=a.map(v=>v[2]);
 return {z,l,r:a,summary:{native:st(z),product:st(l),rms:error(a.map(v=>v[3])),gap:error(a.map(v=>v[6])),match:r.filter(row=>row[9].toLowerCase()=='true').length}};
}
const pair=paired('replay-1-2000.csv',orig+'/3-1-2000',2000);
const old=read(prev+'/evidence/paired.csv').map(r=>r.map(Number));
assert(old.length===2000&&old.every((r,i)=>r[0]===i+1&&r[1]===pair.z[i]));
let summary={main:pair.summary,before:error(old.map(r=>r[5])),gapBefore:error(old.map(r=>(r[9]-r[8])*1e3)),gapWithoutPass:error(old.map(r=>(r[11]-r[8])*1e3))};
if(fs.existsSync(root+'/replay-5-128.csv'))summary.control=paired('replay-5-128.csv',root+'/3-5-128',128).summary;
if(fs.existsSync(root+'/local1.csv')){
 const sr=read(root+'/local1.csv'),native=read(sens+'/zos-3-1.csv');
 assert.equal(sr.length,48);assert.equal(native.length,48);
 const end=sr.map((r,i)=>{
  const v=native[i];assert(+v[0]+3===+r[0]&&r[1].startsWith(v[1]));
  let l=(r[3]-r[2])*1000,h=(r[4]-r[2])*1000,zl=v[6]*10000,zh=v[7]*10000;
  return [+r[0],v[1],zl,l,l-zl,zh,h,h-zh];
 });
 summary.endpoints=error(end.flatMap(r=>[r[4],r[7]]));
 table('sensitivity.csv',[['TDE','Code','ZemaxMinus_um','ReleaseMinus_um','ErrorMinus_um','ZemaxPlus_um','ReleasePlus_um','ErrorPlus_um'],...end]);
}
let w=read(prev+'/evidence/mc-main.csv').map(r=>+r[3]*1e3);
summary.independentBefore=st(w);
const independent=fs.existsSync(root+'/mc-public.csv');
if(independent){
 let results=read(root+'/mc-public.csv'),v=results.map(r=>+r[3]*1e3);
 assert.equal(results.length,2000);assert(results.every((r,i)=>+r[0]===i+1 && Number.isFinite(v[i]) && ((r[5]==='True')===(v[i]<=50))));
 summary.independent=st(v);
 const z=pair.z,l=pair.l,p=pass(z)/2000,u=pass(v)/2000,ci=196*Math.sqrt((p*(1-p)+u*(1-u))/2000);
 summary.diff95=[100*(u-p)-ci,100*(u-p)+ci];
 const lines=[15,20,25,30,35,40,45,50,55,60,65,70,80,90,100].map(t=>{
    const h=[z,l,v,w].map(a=>pass(a,t));
    let reject=z.filter((x,i)=>x<=t&&l[i]>t).length,accept=z.filter((x,i)=>x>t&&l[i]<=t).length;
    return [t,...h,...h.map(y=>y/20),(h[1]-h[0])/20,(h[2]-h[0])/20,reject,accept];
 });
 table('yield.csv',[['Limit_um','Zemax_count','Paired_count','Independent_count','OldIndependent_count','Zemax_pct','Paired_pct','Independent_pct','OldIndependent_pct','PairedDiff_pp','IndependentDiff_pp','PairedExtraReject','PairedExtraAccept'],...lines]);
 write('payload.json',JSON.stringify({trials:pair.r.map((r,i)=>[r[1],r[2],r[4],r[5],old[i][2],r[10]]),independent:v,previous:w,summary}));
}
write('summary.json',JSON.stringify(summary,null,2));
console.log(JSON.stringify({rms:summary.main.rms,gap:summary.main.gap,matched:summary.main.match,control:summary.control?.gap,s:summary.endpoints,ind:summary.independent}));


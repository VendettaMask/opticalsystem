"""Match the same launches at each micromirror, including all gaps and hit positions."""
import json,math
from pathlib import Path
p=Path(__file__).resolve().parent/'mems'
report=json.loads((p/'report.json').read_bytes())["cases"]
out={}
for k,v in report.items():
    cols,rows,w,h,t0,t1,t2,az,address,bits=v['loaded']
    a=math.radians(az)
    rays=json.loads((p/(k+'-rays.json')).read_bytes())['rays']
    results=[]
    for r in rays:
        s=r['segments'];x,y=[s[0][m]for m in ('x','y')]
        assert s[0]['n']==1
        c=int((x/w+.5)*cols);j=int((y/h+.5)*rows)
        idx=[j,c,j*cols+c][address]
        state=(bits//(3**idx))%3
        theta=math.radians([t0,t1,t2][state])
        dx=x-(c+.5)*w/cols+w/2;dy=y-(j+.5)*h/rows+h/2
        item=dict(r=r['ray']['rayNumber'],x=x,y=y,column=c,row=j,state=state,hit=s[1]['hitObj']==2)
        def check(sign):
            t=sign*theta;angle=sign*a
            z=100+(dy*math.cos(angle)-dx*math.sin(angle))*math.tan(t)
            n=(-math.sin(angle)*math.sin(2*t),math.cos(angle)*math.sin(2*t),-math.cos(2*t))
            du=math.cos(angle)*dx+math.sin(angle)*dy
            dv=(math.cos(angle)*dy-math.sin(angle)*dx)/math.cos(t)
            lx=math.cos(angle)*du-math.sin(angle)*dv
            ly=math.sin(angle)*du+math.cos(angle)*dv
            result=dict(hit=abs(lx)<=w/(2*cols) and abs(ly)<=h/(2*rows),z=z,output=n)
            if item['hit']:
                result.update(dz=abs(s[1]['z']-z),dn=max(abs(s[2][m]-val)for m,val in zip(('l','m','n'),n)))
            return result
        item.update(before=check(1),after=check(-1));results.append(item)
    out[k]=dict(rays=len(results),hits=sum(t['hit']for t in results),sample=results)
    for variant in ['before','after']:
        out[k][variant]=dict(hitErrors=sum(t['hit']!=t[variant]['hit']for t in results),
            maxZ=max(t[variant]['dz']for t in results if t['hit']),maxDirection=max(t[variant]['dn'] for t in results if t['hit']))
    print(k,out[k]['hits'],out[k]['before'],out[k]['after'])
(p/'direction.json').write_text(json.dumps(out,indent=2))

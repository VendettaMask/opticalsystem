import csv
from common import *
out=[]
fpath=root/'control-events.csv'
cases=list(csv.DictReader(fpath.open()))
for i,line in enumerate((root/'bin'/'blind'/'data.jsonl').read_bytes().splitlines()):
    m=json.loads(line)
    cases.append(dict(batch='blind',i=i,w=m['w'],h=m['h'],stretch=m['scale']-1,dx=m['delta']))
assert len(cases)==126+85+100+32
for t in cases:
    W,H,k=int(t['w']),int(t['h']),float(t['stretch'])
    j=np.arange(13,17)
    keep=(14.5*k<=.25)&(float(t['dx'])-j*k>=5)&(float(t['dx'])-j*k<6)
    if not any(keep):continue
    cols=W-1-j[keep]
    rows=np.arange(H)
    cx,cy=np.meshgrid(cols,rows)
    file=(root if t['batch'] in ('margin','blind') else registration)/'bin'/t['batch']/("case%03d.png"%int(t['i']))
    with Image.open(file) as frame: values=np.asarray(frame.convert('RGB'),dtype=np.int16)[:,cols]
    x=cx+k*(cx-(W-1)/2)
    y=cy+k*(cy-(H-1)/2)
    sx=cx+(((values[:,:,0]-1)//4-cx+32)%64)-32
    sy=cy+(((values[:,:,1]-1)//4-cy+32)%64)-32
    rx=x+(1+k)*(cx+1)/(2*W-1)
    ry=y+(1+k)*np.where(cy<H/2,cy+1,cy-H)/(2*H-1)
    valid=(values[:,:,2]>0)&(y>=0)&(y<=H-1)
    phys=(sx==np.rint(x))&(sy==np.rint(y))
    reg=(sx==np.rint(rx))&(sy==np.rint(ry))
    out.append(dict(batch=t['batch'],i=t['i'],width=W,height=H,k=k,columns=len(cols),count=int(valid.sum()),rawErrors=int((valid&~phys).sum()),regErrors=int((valid&~reg).sum())))
with open(root/'margin-check.csv','w',newline='') as f:
    wtr=csv.DictWriter(f,fieldnames=out[0]);wtr.writeheader();wtr.writerows(out)
for batch in ('symmetry','holdout','margin','blind'):
    cases=[t for t in out if t['batch']==batch]
    print(batch,len(cases),*(sum(t[f] for t in cases) for f in ('count','rawErrors','regErrors')))
    for t in cases:
        assert t['rawErrors']<=t['regErrors'],t

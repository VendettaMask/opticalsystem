"""Extract the independently measured plane transitions. Does not read either lens image."""
from pathlib import Path
import numpy as np
import csv, json, hashlib
root=Path(__file__).resolve().parent
def entries(tag):
    return (root/'bin'/tag/'data.jsonl').read_bytes().splitlines()
records=[]
for batch in ('bracket','symmetry'):
    for k,line in enumerate(entries(batch)):
        data=json.loads(line)
        w,h=data['w'],data['h']
        q=data['scale']
        vals={key:data[key] for key in ('w','h','size','fields','delta','scale')}
        vals['record']=hashlib.sha256(line).hexdigest()
        vals['batch'],vals['index']=batch,k
        slope=q*(1+1/(2*w-1))-1
        excess=(w-3)/2*(q-1)+q*(w-1)/(2*w-1)-1.5
        vals.update(slope=slope,excess=excess,phase=excess-3.5*slope)
        vals['middleDark']=data['row'][0][-2]==0
        vals['axisDark']=data['row'][1][-2]==0
        records.append(vals)
assert len(records)==486
def write(file,rows):
    with (root/file).open('w',newline='',encoding='utf8') as f:
        w=csv.DictWriter(f,fieldnames=rows[0].keys())
        w.writeheader()
        w.writerows(rows)
write('measured.csv',records)
limits=[]
for i in range(0,360,20):
    def bracket(items,lower):
        one,two=[[r for r in items if r['middleDark']==state] for state in [not lower,lower]]
        return max(one,key=lambda r:r['delta']),min(two,key=lambda r:r['delta'])
    lo,mid=bracket(records[i:i+10],True)
    hi,end=bracket(records[i+10:i+20],False)
    limits.append(dict(w=lo['w'],lowStart=lo['delta'],lowEnd=mid['delta'],highStart=hi['delta'],highEnd=end['delta'],
        inwardLow=lo['excess']/lo['slope'],inwardHigh=mid['excess']/mid['slope'],phaseLow=hi['phase'],phaseHigh=end['phase']))
write('limits.csv',limits)
print('entry range',min(r['inwardLow'] for r in limits),max(r['inwardHigh'] for r in limits))
print('exit phase',min(r['phaseLow'] for r in limits),np.median([(r['phaseLow']+r['phaseHigh'])/2 for r in limits]),max(r['phaseHigh'] for r in limits))
checks=[]
for tag in ('controls','boundaries'):
    for item in csv.DictReader((root/(tag+'.csv')).open()):

        w=int(item['width'])
        q=float(item['scale'])
        if q<=1 or (w-3)*(q-1)/2>1.5:continue
        offset=(w-3)*(q-1)/2+q*(w-1)/(2*w-1)
        phase=offset-1.5-3.5*(q*(1+1/(2*w-1))-1)
        for band in ['third','half']:
            if band+'_x_minus_2' not in item:continue
            dark=not item[band+'_x_minus_2']
            expected=0<phase<1/24
            checks.append(dict(batch=tag,width=w,delta=item['delta'],band=band,measured=dark,estimated=expected,correct=expected==dark))
print('predicted class',sum(r['correct'] for r in checks),len(checks),'dark',sum(r['measured'] for r in checks),'recalled',sum(r['measured'] and r['correct'] for r in checks))
write('phase-check.csv',checks)

# Compare the independently coded address over every available interior X.
# This is a nearest-address diagnostic, not the convolved signal comparison.
from PIL import Image
observations=[]
for j,line in enumerate(entries("symmetry")):
    meta=json.loads(line)
    w,h=meta["w"],meta["h"]
    scale=meta["scale"]
    with Image.open(root/"bin/symmetry"/f"case{j:03}.png") as image:
        codes=np.asarray(image.convert("RGB"),dtype=np.int16)
    row,col=np.indices((h,w))
    ip=col+(scale-1)*(col-(w-1)/2)
    jp=row+(scale-1)*(row-(h-1)/2)
    reg=ip+(col+1)*scale/(2*w-1)
    actual=col+(((codes[:,:,0]-1)//4-col+32)%64-32)
    seam=abs(row-(h-1)/2)
    valid=(codes[:,:,2]>0)&(ip>=16)&(jp>=16)&(ip<w-16)&(jp<h-16)
    straddle=(seam>=3)&(seam<=7)&((scale-1)*7.5 <= .25)
    raw=np.rint(ip)
    initial=np.rint(reg)
    revised=np.where(straddle,raw,initial)
    before=np.count_nonzero(valid&(initial!=actual))
    after=np.count_nonzero(valid&(revised!=actual))
    observations.append(dict(index=j,width=w,height=h,kernel=meta['size'],fields=meta['fields'],scale=scale,
                             decoded=np.count_nonzero(valid),before=before,after=after))
write('symmetry-guard.csv',observations)
print('fold check',len(observations),sum(v['decoded'] for v in observations),sum(v['before'] for v in observations),
      sum(v['after'] for v in observations),sum(v['before']<v['after'] for v in observations))
# Compare the independently coded address over every available interior X.
# This is a nearest-address diagnostic, not the convolved signal comparison.
from PIL import Image
observations=[]
for j,line in enumerate(entries("holdout")):
    meta=json.loads(line)
    w,h=meta["w"],meta["h"]
    scale=meta["scale"]
    with Image.open(root/"bin/holdout"/f"case{j:03}.png") as image:
        codes=np.asarray(image.convert("RGB"),dtype=np.int16)
    row,col=np.indices((h,w))
    ip=col+(scale-1)*(col-(w-1)/2)
    jp=row+(scale-1)*(row-(h-1)/2)
    reg=ip+(col+1)*scale/(2*w-1)
    actual=col+(((codes[:,:,0]-1)//4-col+32)%64-32)
    seam=abs(row-(h-1)/2)
    valid=(codes[:,:,2]>0)&(ip>=16)&(jp>=16)&(ip<w-16)&(jp<h-16)
    straddle=(seam>=3)&(seam<=7)&((scale-1)*7.5 <= .25)
    raw=np.rint(ip)
    initial=np.rint(reg)
    revised=np.where(straddle,raw,initial)
    before=np.count_nonzero(valid&(initial!=actual))
    after=np.count_nonzero(valid&(revised!=actual))
    observations.append(dict(index=j,width=w,height=h,kernel=meta['size'],fields=meta['fields'],scale=scale,
                             decoded=np.count_nonzero(valid),before=before,after=after))
write('holdout-guard.csv',observations)
print('fold check',len(observations),sum(v['decoded'] for v in observations),sum(v['before'] for v in observations),
      sum(v['after'] for v in observations),sum(v['before']<v['after'] for v in observations))

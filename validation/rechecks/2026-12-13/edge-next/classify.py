from common import *
import csv
result=[]
for batch in ['symmetry','holdout','margin']:
 for i,line in enumerate(((root if batch=='margin' else registration)/f'bin/{batch}/data.jsonl').read_bytes().splitlines()):
  meta=json.loads(line)
  W,H=meta['w'],meta['h'];r,c=np.indices((H,W));q=meta['scale']
  code=np.array(Image.open((root if batch=='margin' else registration)/f'bin/{batch}/case{i:03}.png').convert('RGB'),dtype=np.int16)
  cx,cy=code[:,:,0],code[:,:,1]
  sx=c+(((cx-1)//4-c+32)%64)-32;sy=r+(((cy-1)//4-r+32)%64)-32
  x=c+(q-1)*(c-(W-1)/2);y=r+(q-1)*(r-(H-1)/2)
  rx=x+q*(c+1)/(2*W-1);ry=y+q*np.where(r<H/2,r+1,r-H)/(2*H-1)
  grid=((sx==np.rint(x))&(sy==np.rint(y)))
  gridreg=((sx==np.rint(rx))&(sy==np.rint(ry)))
  xx=((sx==np.rint(x)));xreg=(sx==np.rint(rx));yy=(sy==np.rint(y));yreg=(sy==np.rint(ry))
  valid=(cx>0)&(cy>0)&(code[:,:,2]>0)
  def status(raw,reg,axis,area):
   mask=valid&(raw!=reg)&area
   tot=mask.sum(axis=axis);ratio=(raw&mask).sum(axis=axis)/np.maximum(1,tot)
   return ''.join(np.where(tot==0,'-',np.where(ratio>.95,'X',np.where(ratio<.05,'.','?'))))
  result.append(dict(batch=batch,i=i,w=W,h=H,stretch=q-1,dx=meta['delta'],dy=(H-1)/2*(q-1),
         right=status(grid,gridreg,0,(r>=32)&(r<H-32)&(abs(r-(H-1)/2)>10))[:-21:-1],top=status(grid,gridreg,1,(c>=32)&(c<W-32))[:20],
         rx=status(xx,xreg,0,(r>=32)&(r<H-32)&(abs(r-(H-1)/2)>10))[:-21:-1],ry=status(yy,yreg,0,(r>=32)&(r<H-32)&(abs(r-(H-1)/2)>10))[:-21:-1]))
with open(root/'control-events.csv','w',newline='') as f:
 out=csv.DictWriter(f,fieldnames=result[0]);out.writeheader();out.writerows(result)

from pathlib import Path
import math,json, numpy as np
from PIL import Image
base=Path(__file__).resolve().parent
assets=base.parents[3]/"src/OpticalSystemDesign.App/Assets/NonSequentialExamples"
letter=np.array(Image.open(next(assets.rglob('letterf.bmp'))).convert('L'))
def samples(count):
 x=[1<<31]
 for j in range(1,32):x.append(x[j-1]^(x[j-1]>>1))
 y=[1<<31,1<<30]
 for j in range(2,32):y.append(y[j-2]^(y[j-2]>>2)^y[j-1])
 gray=np.arange(1,count+1,dtype=np.uint32)
 gray^=gray>>1
 def axis(v):
  q=np.zeros(count,dtype=np.uint32)
  for j,d in enumerate(v):q^=((gray>>j)&1)*d
  return q/2**32-.5
 return axis(x),axis(y)
def read(k):return json.loads((base/(k+'.json')).read_text(encoding='utf-8'))
x,y=samples(1000000)
for k,w in [('inter1',20),('inter3',24),('cube',12),('fringes',20)]:
 r=read(k+'-rays')['rays']
 print(k,max(abs(y[i%32]*w-row['segments'][0]['y'])for i,row in enumerate(r)))
mask=letter[((.5-y)*7).astype(int),((.5-x)*7).astype(int)]>0
for key,m in [('input',np.ones(1000000,dtype=bool)),('slide',mask)]:
 xo,yo=x[m],y[m]
 idx=((.5+xo)*250).astype(int) + 250*((.5+yo)*250).astype(int)
 counts=np.bincount(idx,minlength=62500)
 b=np.array(read(key+'-5'))
 print(key,counts.sum(),b.sum()*1e6,'L1 counts',abs(counts-np.rint(b*1e6)).sum(),max(abs(counts-np.rint(b*1e6))))
 print('vertical flip',abs(counts-np.rint(b.reshape((250,250))[::-1].ravel()*1e6)).sum())
print('out',sum(read('exit-5')))

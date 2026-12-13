import numpy as np,struct,gzip,json
from pathlib import Path
from itertools import permutations
v=np.frombuffer(gzip.decompress(Path('sample.DDV.gz').read_bytes()),'<f8',offset=628).reshape(-1,5)[:,0]*256
buf=Path('sample.ZRD').read_bytes()
pos=8
hw=np.array([1.2,1.2,10.]); shape=np.array([101,101,25]);pitch=2*hw/shape
bins=[np.zeros(tuple(shape)) for _ in range(3)]
while pos<len(buf):
 n=struct.unpack_from('<i',buf,pos)[0];pos+=4
 old=set();last=None
 for j in range(n):
  r=struct.unpack_from('<10i25d',buf,pos);pos+=240
  b=np.array(r[12:15])
  if j!=0 and r[5] in (5,6):
   start,end=(a+hw)/pitch,(b+hw)/pitch
   d=end-start
   ts=[0,1]
   for x,y in zip(start,end):
    if x==y:continue
    ts.extend([(k-x)/(y-x) for k in range(int(min(x,y))+1,int(max(x,y))+1)if 1e-11<(k-x)/(y-x)<1-1e-11])
   ts.sort()
   for t,u in zip(ts,ts[1:]):
    key=tuple(np.floor(start+.5*(t+u)*d).astype(int))
    bins[0][key]+=1
    if key!=last:bins[1][key]+=1
    if key not in old:bins[2][key]+=1
    old.add(key);last=key
  else:last=None
  a=b
for j,b in enumerate(bins):
 print(j,b.sum(),v.sum())
 for dims in permutations(range(3)):
  for signs in range(8):
   w=b.transpose(dims)[tuple(slice(None,None,-1 if signs&(1<<i)else 1)for i in range(3))].ravel()
   if np.abs(w-v).sum()<1000:print(dims,signs,np.abs(w-v).sum(),np.sum(w!=v))

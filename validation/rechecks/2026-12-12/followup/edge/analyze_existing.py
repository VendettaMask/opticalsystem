import json,math,csv
from pathlib import Path
p=Path('validation/rechecks/2026-12-12/accuracy/lattice/native-raster.json')
out=Path('validation/rechecks/2026-12-12/followup/edge')
data=json.loads(p.read_text(encoding='utf-8-sig'))
rows=[]
def fit(series,axis,scale):
 # code is 4*i+3 (mod 256). Decode integer source cell. Compare to affine pixel-center prediction.
 n=len(series); c=n//2
 obs=[]; pts=[]
 for j,rgb in enumerate(series):
  code=rgb[0] if axis=='x' else rgb[1]
  if rgb==(0,0,0): continue
  expected=c+(j-c)*scale
  choices=[((code-3)/4+k*64) for k in range(-12,13)]
  val=min(choices,key=lambda z:abs(z-expected))
  obs.append(val);pts.append(j)
 # OLS affine fit over all live pixels
 xm=sum(pts)/len(pts); ym=sum(obs)/len(obs)
 slope=sum((x-xm)*(y-ym) for x,y in zip(pts,obs))/sum((x-xm)**2 for x in pts)
 intercept=ym-slope*xm
 resid=[y-(intercept+slope*x) for x,y in zip(pts,obs)]
 valid=[j for j,rgb in enumerate(series) if rgb!=(0,0,0)]
 # in the edge 16, report encoded decoded source coordinates and range
 return slope,intercept,max(map(abs,resid)),min(valid),max(valid),[(j,obs[pts.index(j)]) for j in [0,1,2,3,4,5,n-6,n-5,n-4,n-3,n-2,n-1] if j in pts]
for d in data:
 scale=d['scale']
 for axis,series in [('x',d['centerRow']),('y',d['centerColumn'])]:
  slope,intercept,resid,lo,hi,edge=fit(series,axis,scale)
  n=len(series); center=n//2
  expected_intercept=center*(1-scale)
  rows.append(dict(scale=scale,axis=axis,samples=len(series),first_live=lo,last_live=hi,slope_fit=slope,expected_slope=scale,slope_error=slope-scale,intercept_fit=intercept,center_origin_intercept=expected_intercept,intercept_error=intercept-expected_intercept,max_residual_source_pixels=resid,edge_decoded_source_coords=json.dumps(edge)))
with (out/'scale-summary.csv').open('w',newline='',encoding='utf-8-sig') as f:
 w=csv.DictWriter(f,fieldnames=rows[0].keys());w.writeheader();w.writerows(rows)
for r in rows:
 print(f"{r['scale']:8g} {r['axis']} span={r['first_live']}..{r['last_live']} slope={r['slope_fit']:.7f} Δm={r['slope_error']:+.7f} bΔ={r['intercept_error']:+.4f} maxres={r['max_residual_source_pixels']:.3f}")

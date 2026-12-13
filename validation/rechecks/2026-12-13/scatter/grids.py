"""Check projected angular shape against full-resolution native controls. No pixel fit or clipping."""
from math import radians,sqrt,sin,cos,pi,log,fsum,expm1,acos
from bisect import bisect
import cmath,json
from pathlib import Path
out=Path(__file__).resolve().parent
records=json.loads((out/'native-grids.json').read_text())['records']
results=[]
def tis(h,b):
    q=1+b-h*h
    return .01*pi*log((q+sqrt(q*q+4*b*h*h))/(2*b))
for rec in records:
    deg=rec['angle'];a=radians(deg);h=sin(a);c=cos(a);m=complex(.7,7)
    q=cmath.sqrt(m*m-h*h)
    rs=abs((c-q)/(c+q))**2
    i=0 if deg<45 else 1
    h0,h1=[0,sqrt(.5),sin(radians(70))][i:i+2]
    b0,b1=[.015,.00552,.001][i:i+2]
    t=min(1,max(0,(h-h0)/(h1-h0)))
    f0=(1-t)*tis(h0,b0);f1=t*tis(h1,b1)
    b=(1-t)*b0+t*b1
    controls={
        'nodes':[(h0,b0,1-t),(h1,b1,t)],
        'specular':[(h,b0,f0/tis(h,b0)),(h,b1,f1/tis(h,b1))],
        'fixedB':[(h,b,(f0+f1)/tis(h,b))],
        'pickRowByCosine':[(h,b0,(1-t)*(f0+f1)/tis(h,b0)),(h,b1,t*(f0+f1)/tis(h,b1))],
    }
    for key,bmix in (('geometricB',b0**(1-t)*b1**t),('sqrtB',((1-t)*sqrt(b0)+t*sqrt(b1))**2)):
        controls[key]=[(h,bmix,(f0+f1)/tis(h,bmix))]
    ny=sin(radians(135-deg));nz=-cos(radians(135-deg))
    def quantile(r0,r1):
        # Independent inverse-CDF interpolation on projected radii centered on the specular ray.
        def radius(b,r,u):return sqrt(b*expm1(u*log(1+r*r/b)))
        def coverage(r):
            if r<=1-h:return 1
            if r>=1+h:return 0
            return acos((r*r+h*h-1)/(2*r*h))/pi
        size=32768
        radii=[(1-t)*radius(b0,r0,i/size)+t*radius(b1,r1,i/size) for i in range(size+1)]
        annuli=list(zip(radii,radii[1:]))
        scaling=(f0+f1)/(.01*pi*fsum(coverage((l+r)/2) for l,r in annuli))
        dens=[scaling/(r*r-l*l) for l,r in annuli]
        def density(xx,p):
            i=bisect(radii,sqrt(xx+(p-h)**2))-1
            return dens[i] if i<size else 0
        return density
    if 0<t<1:
        controls['quantile2']=quantile(2,2)
        controls['quantile1h']=quantile(1+h,1+h)
        controls['quantile1row']=quantile(1+h0,1+h1)
    def projected(x,y,z):
        d=x*x+y*y+z*z
        return x*x/d,(y*(-nz)+z*ny)/sqrt(d),max(0,y*ny+z*nz)*z*rs*.01/(d*d)
    def pixel(params,x,y):
        xx,p,w=projected(x,y,5)
        if w==0:return 0
        if callable(params):return w*params(xx,p)
        return w*sum(weight/(bb+xx+(p-hh)**2) for hh,bb,weight in params)
    actual=rec['detectors'][1]['grid']
    summary=dict(angle=deg,nativeSpecular=rec['detectors'][0]['power'],directSpecular=rs*(1-f0-f1),
        native=rec['detectors'][1]['power'],hypotheses={})
    n=120
    for name,params in controls.items():
        diff=[];total=0
        for y in range(n):
            for x in range(n):
                value=fsum(pixel(params,-5+(x+u)*10/n,(y+v)*10/n) for u in (.211324865405187,.788675134594813) for v in (.211324865405187,.788675134594813))*25/(n*n)
                if 59<=x<=60 and 59<=y<=60:
                    # The preceding specular detector shadows this solid angle.
                    xx,p,w=projected((x-59.5)*.01,5+(y-59.5)*.01,4.999)
                    value-=.0001*w*(params(xx,p) if callable(params) else sum(weight/(bb+xx+(p-hh)**2) for hh,bb,weight in params))
                delta=value-actual[y][x];total+=value;diff.append(delta)
        summary['hypotheses'][name]=dict(expected=total,difference=total-summary['native'],
            meanAbs=fsum(map(abs,diff))/len(diff),rms=sqrt(fsum(v*v for v in diff)/len(diff)),maxAbs=max(map(abs,diff)))
    results.append(summary)
    print(deg,summary['native'],summary['directSpecular']-summary['nativeSpecular'],{k:(v['rms'],v['difference']) for k,v in summary['hypotheses'].items()})
(out/'grids.json').write_text(json.dumps(results,indent=2))

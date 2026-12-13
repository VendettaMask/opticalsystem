"""Independent vector quadrature for these 640 x 480 controls, before byte quantization."""
import numpy as np
from projection import footprint,sample


def current(x,y,z,q,*,prior_edge=False):
    # All six captures are unit-pitch PSFs and use a one-cell convolution halo.
    h,w=x.shape
    row,col=np.indices((h,w))
    du,dc=np.gradient(x)
    dr,dv=np.gradient(y)
    ax,ay=dc-1,dr-1
    lx,ly=np.abs(ax)+np.abs(du),np.abs(ay)+np.abs(dv)
    assert np.all(lx<1) and np.all(ly<1)
    mirror=np.max(abs(x-x[::-1]))<1e-10 and np.max(abs(y+y[::-1]-h+1))<1e-10
    expand=(x.min()<0 and x.max()>w-1 and y.min()<0 and y.max()>h-1)
    compact=(x.min()>=0 and x.max()<=w-1 and y.min()>=0 and y.max()<=h-1)
    def project(X,Y):
        return sample(z,footprint(X,ax,du)+1,footprint(Y,ay,dv)+1)
    physical=project(x,y)
    conc=sample(q,(x+.5)*2/w,(y+.5)*2/h)
    multi=np.clip(1/conc-1,0,1)
    if compact:
        assert multi.min()==1
        return physical
    assert expand
    u=(col+1)/(2*w-1)
    v=np.where(mirror&(row<h/2),row+1,row-h)/(2*h-1)
    rx=x+dc*u+du*v
    ry=y+dr*v+dv*u
    dx,dy=np.minimum(x,w-1-x),np.minimum(y,h-1-y)
    gap=np.minimum(dx,dy)
    def coverage(t,n):
        return np.clip(np.minimum(t+1,n-t),0,1)
    support=np.ones_like(x)
    edges=((rx,dx,w,col==w-1),(ry,dy,h,(row==0)|(mirror&(row==h-1))))
    for rc,edge,n,last in edges:
        fraction=coverage(rc,n)
        support*=np.where(last,fraction,1-multi*conc*np.maximum(0,1-2*np.abs(edge))*(1-fraction))
    # Accumulate the area of the residual square falling inside
    # [0,1/24] in registration phase via truncated-power convolutions.
    def crossing(rc,det,a,b,n,sgn):
        m=sgn*(rc-det)-1.5-3.5*(a+(1+a)/(2*n-1))
        da,db=abs(a),abs(b)
        if not prior_edge:
            # Vector replay for the two full-size 32 pitch controls.
            # Interpolate registered displacement and the full Jacobian
            # at the same inward half-step on the physical inverse grid.
            u=col-3.5*sgn*(n==w)
            v=row-3.5*sgn*(n==h)
            normal=sample(a,u,v)
            tangent=sample(b,u,v)
            take=(normal>0)&(normal+abs(tangent)<1)
            m=np.where(take,sgn*sample(rc-det,u,v)-1.5,m)
            da=np.where(take,normal,da)
            db=np.where(take,abs(tangent),db)
        width=(da+db)*.5
        def cdf(t):
            # measure {(u,v) in [-.5,.5]^2 : a*u+b*v <= t}
            l=np.maximum(da,db)
            s=np.minimum(da,db)
            tail=np.where(abs(t)<(l-s)*.5,.5-abs(t)/np.maximum(l,1e-24),
                    np.maximum(width-abs(t),0)**2/np.maximum(2*l*s,1e-28))
            return np.where(t<0,tail,1-tail)
        live=(a>0)&(np.where(sgn>0,rc>n-.5,rc<-.5))
        return np.where(live,cdf(m)-cdf(m-1/24),0)
    wx=crossing(rx,col,ax,du,w,1)
    wy=crossing(ry,row,ay,dv,h,np.where(mirror&(row>=h/2),1,-1))
    # On the opposite side the one-based offset does not advance outwards.
    # Here only a handful of bins straddle the limit. Integrate the sign
    # intervals along the measured grid with the original cosine window.
    for rc,sgn,normal,wt,n in [(rx,-1,True,wx,w),(ry,1,False,wy,h)]:
        if not normal and mirror:
            continue
        for r,c in zip(*np.where(rc<-.5 if sgn<0 else rc>n-.5)):
            span=(c if normal else r)-sgn*16
            if not 0<span<n-1:
                continue
            k=np.arange(17)
            line=rc[r,c-sgn*k] if normal else rc[r-sgn*k,c]
            g=sgn*(line-(-.5 if sgn<0 else n-.5))+k
            stops=[0]+[i+g[i]/(g[i]-g[i+1]) for i in range(16) if (g[i]>0)!=(g[i+1]>0)]+[16]
            phi=np.array(stops)/16
            energy=np.diff(phi+np.sin(np.pi*phi)/np.pi)[::2].sum()
            wt[r,c]=2*energy*(1-energy)
    rim=(1-wy)*((1-wx)*physical+wx*project(rx,y))+wy*((1-wx)*project(x,ry)+wx*project(rx,ry))
    eligible=(dx>=-.5*(1+lx))&(dy>=-.5*(1+ly))
    tx,ty=(col==0)|(col==w-1),(row==0)|(row==h-1)
    weight=multi*np.clip(1-2*np.maximum(0,gap-.5)/np.minimum(32,np.sqrt(1/conc)),0,1)
    weight=np.where(eligible&~tx&~ty,weight,0)
    inward=(tx^ty)&np.where(tx,(dx<0)&((rx-x)*(w-1-2*x)>0),(dy<0)&((ry-y)*(h-1-2*y)>0))
    share=multi*coverage(footprint(rx,ax,du),w)*coverage(footprint(ry,ay,dv),h)
    weight=np.where(inward,share,weight)
    rim=np.where(inward,project(rx,ry),rim)
    distance=abs(row-(h-1)/2)
    seam=np.clip(np.minimum(distance-2.5,7.5-distance),0,1) * ((ay>=0)&(7.5*ay<=.25)) if mirror else 0
    normal=np.minimum(abs(2*y-h+1)/32,1) if mirror else 1
    def shifted(k):
        yp=y+(ry-y)*normal*k
        return (1-seam)*project(x+(rx-x)*k,yp)+seam*project(x,yp)
    projected=shifted(1)
    half=np.minimum(16,.5/conc)
    gapx=dx-np.minimum(half,16*(abs(dc)+abs(du)))
    gapy=dy-np.minimum(half,16*(abs(dr)+abs(dv)))
    py=y+(ry-y)*normal
    confidence=np.clip(2*np.minimum(abs(rx%1-.5)/np.maximum(lx,1e-20),abs(py%1-.5)/np.maximum(ly,1e-20)),0,1)
    spread=np.sqrt(multi)
    spread+=confidence*(np.minimum(1,spread/np.maximum(np.maximum(lx,ly),1e-20))-spread)
    bin_share=spread*np.clip(np.minimum(gapx,gapy),0,1)
    t=np.clip(gap/16,0,1)
    blend=t*(2-t)
    x0=x+(rx-x)*blend*normal
    y0=y+(ry-y)*blend*normal
    def ramp(x):
        f=x%1
        return np.floor(x)+f**4/(f**4+(1-f)**4)
    edge=sample(z,1+np.where(dx<0,x,ramp(x0)),1+np.where(dy<0,y,ramp(y0)))
    # Limit expensive monotone reconstruction to points that need it.
    side=np.clip(gap/17,0,1)
    point=np.sqrt(conc)
    point=np.divide(point*side**2,1-point+point*side**2,out=np.ones_like(x),where=point<1)
    core=projected.copy()
    sel=(weight<1)&(bin_share<1)&(gap>=0)
    P=scaled(z,x[sel]+1,y[sel]+1)
    C=scaled(z,ramp(x0[sel])+1,ramp(y0[sel])+1)
    C+=multi[sel]*(shifted(blend)[sel]-C)
    combined=C+point[sel]*(P-C)
    core[sel]+=(1-bin_share[sel])*(combined-core[sel])
    output=weight*rim+(1-weight)*support*np.where(gap<-.5,0,np.where(gap<0,edge,core))
    if not prior_edge and mirror:
        drift=np.maximum(lx,ly)
        use=(multi==1)&(dx>=0)&(dy>=0)&(ax>=0)&(ay>=0)&(14.5*drift<=.25)
        use&=(w-1-col>=13)&(w-1-col<=16)&(x-col>=5)&(x-col<6)
        output=np.where(use,physical,output)
    return output

def cubic(a,b,c,d,u):
 def m(x,y):
  return np.divide(2*x*y,x+y,out=np.zeros_like(x),where=x*y>0)
 return b+u*u*(3-2*u)*(c-b)+u*(1-u)*((1-u)*m(b-a,c-b)-u*m(c-b,d-c))

def scaled(z,x,y):
 h,w=z.shape[0]-2,z.shape[1]-2
 fx=x%1;fy=y%1
 i=x.astype(int);j=y.astype(int)
 def row(q):
  return cubic(*(z[q,(i+k).clip(0,w+1)] for k in (-1,0,1,2)),fx)
 return cubic(*(row((j+k).clip(0,h+1)) for k in (-1,0,1,2)),fy)


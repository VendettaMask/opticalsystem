"""Independent vector projection of equal-pitch angular 640x480 controls using 32x32 kernels."""
import numpy as np

def footprint(t, a, b):
    base = np.floor(t)
    maximum = np.maximum(abs(a),abs(b))
    minimum = np.minimum(abs(a),abs(b))
    distance = abs(t-base-.5)
    support = (maximum+minimum)/2
    area = np.where(distance>=support,0,np.where(distance<=(maximum-minimum)/2,.5-distance/np.maximum(maximum,1e-40),.5*(support-distance)**2/np.maximum(maximum*minimum,1e-40)))
    return base+np.where(t-base>.5,1-area,area)
def sample(z, x, y):
    x = np.clip(x, 0, z.shape[1]-1)
    y = np.clip(y, 0, z.shape[0]-1)
    a, b = x.astype(int), y.astype(int)
    ax, by = np.minimum(a+1, z.shape[1]-1), np.minimum(b+1, z.shape[0]-1)
    u, v = x-a, y-b
    return ((1-u)*z[b,a]+u*z[b,ax])*(1-v) + ((1-u)*z[by,a]+u*z[by,ax])*v
def sim(x,y,z,q,orig):
    h,w=x.shape
    yy,xx=np.indices((h,w))
    ux,uy=np.gradient(x)[::-1]
    vx,vy=np.gradient(y)[::-1]
    sp=x.min()<0 or x.max()>w-1 or y.min()<0 or y.max()>h-1
    mir=np.max(np.abs(x-x[::-1]))<=1e-10 and np.max(np.abs(y+y[::-1]-h+1))<=1e-10
    u=(xx+1)/(2*w-1) if sp else np.zeros_like(x)
    v=np.where(mir & (yy<h/2), yy+1, yy-h)/(2*h-1) if sp else np.zeros_like(x)
    rx,ry=x+u*ux+v*uy,y+u*vx+v*vy
    dx,dy=np.minimum(x,w-1-x), np.minimum(y,h-1-y)
    wx,wy=abs(ux-1)+abs(uy),abs(vy-1)+abs(vx)
    px,py=footprint(x,ux-1,uy),footprint(y,vy-1,vx)
    q2=sample(q,2*(x+.5)/w,2*(y+.5)/h)
    lowX=dx+.5
    lowY=dy+.5
    mask=(lowX >= -.5*wx)&(lowY >= -.5*wy)
    def edge(rc,n,axis):
        # For these full-pitch controls the PSF half width is 16.
        ind=np.arange(n).reshape((1,-1) if axis else (-1,1))
        sign=np.where(rc<0,-1,1)
        far=ind-16*sign
        mid=np.maximum(-.5-rc,rc-(n-.5))
        use=(far>0)&(far<n-1)&(mid>0)&mask
        r,c=np.where(use)
        a=c if axis else r
        steps=np.arange(17)
        idx=a[:,None]-steps*sign[use][:,None]
        curve=rc[r[:,None],idx] if axis else rc[idx,c[:,None]]
        residual=mid[use][:,None]-sign[use][:,None]*(rc[use][:,None]-curve)+steps
        lo,hi=residual[:,:-1],residual[:,1:]
        # Integrate each piecewise linear interval's positive part.
        u=np.clip(np.divide(lo,lo-hi,out=np.zeros_like(lo),where=lo!=hi),0,1)
        left=np.where(lo>0,0,np.where(hi>0,u,1))
        right=np.where(hi>0,1,np.where(lo>0,u,0))
        def integral(s):
            t=(steps[:-1]+s)/16
            return t+np.sin(t*np.pi)/np.pi
        share=np.where((lo>0)|(hi>0),integral(right)-integral(left),0).sum(axis=1)
        p=np.zeros_like(rc)
        p[use]=np.clip(share,0,1)
        return 2*p*(1-p)
    if sp:
        crossing= (xx>0)&(xx<w-1)&(yy>0)&(yy<h-1)
        weightX=edge(rx,w,1)
        weightY=edge(ry,h,0)
        a=sample(z,px+1,py+1)
        b=sample(z,footprint(rx,ux-1,uy)+1,footprint(ry,vy-1,vx)+1)
        bx=sample(z,footprint(rx,ux-1,uy)+1,py+1)
        by=sample(z,px+1,footprint(ry,vy-1,vx)+1)
        pos=((1-weightX)*a+weightX*bx)*(1-weightY)+((1-weightX)*by+weightX*b)*weightY
        eligible=mask&crossing
        edge=np.clip(1-2*(np.minimum(dx,dy)-.5)/np.minimum(32,np.sqrt(1/q2)),0,1)
        pos=orig+(pos-orig)*edge*np.clip(1/q2-1,0,1)
        tx=(xx==0)|(xx==w-1)
        ty=(yy==0)|(yy==h-1)
        inward=np.where(tx,(dx<0)&np.where(x<0,rx>x,rx<x),(dy<0)&np.where(y<0,ry>y,ry<y))
        end=(tx^ty)&inward&(dx>-1)&(dy>-1)
        def coverage(t,n):
            return np.clip(np.minimum(t+1,n-t),0,1)
        share=coverage(footprint(rx,ux-1,uy),w)*coverage(footprint(ry,vy-1,vx),h)
        pos=np.where(end,orig+(b-orig)*share*np.clip(1/q2-1,0,1),pos)
        eligible |= end
    else:
        pos=sample(z,px+1,py+1)
        eligible=mask&(q2<=.5)
    value=np.where(eligible,pos,orig)
    if sp:
        m=np.clip(1/q2-1,0,1)
        shiftY=np.minimum(1,np.abs(2*y-h+1)/32) if mir else 1
        ry=y+(ry-y)*shiftY
        g=sample(z,footprint(rx,ux-1,uy)+1,footprint(ry,vy-1,vx)+1)
        ex=.5*np.minimum(32,1/q2)
        edge=np.clip(np.minimum(dx,dy)-ex,0,1)
        size=np.maximum(wx,wy)
        gap=np.minimum(abs(rx-np.floor(rx)-.5)/np.maximum(1e-12,wx),abs(ry-np.floor(ry)-.5)/np.maximum(1e-12,wy))
        confidence=np.minimum(1,2*gap)
        alpha=np.minimum(1,np.sqrt(m)/np.maximum(1e-12,size))
        prev=edge*np.sqrt(m)
        extra=edge*confidence*(alpha-np.sqrt(m))
        value+=np.where(prev<1,extra/np.maximum(1e-12,1-prev)*(g-orig),0)
    return value

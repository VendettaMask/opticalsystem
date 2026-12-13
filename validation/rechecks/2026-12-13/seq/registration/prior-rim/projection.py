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
        inward=np.take_along_axis(rc, np.clip(far,0,n-1), axis)
        span=sign*(rc-inward)-16
        mid=np.maximum(-.5-rc,rc-(n-.5))
        t=np.divide(mid,span,out=np.zeros_like(mid),where=(far>0)&(far<n-1)&(mid>0)&(span>mid))
        p=t+np.sin(np.pi*t)/np.pi
        return 2*p*(1-p)
    if sp:
        crossing= (xx>0)&(xx<w-1)&(yy>0)&(yy<h-1)
        weightX=edge(rx,w,1)
        weightY=edge(ry,h,0)
        a=sample(z,px+1,py+1)
        b=sample(z,footprint(rx,ux-1,uy)+1,footprint(ry,vy-1,vx)+1)
        pos=a+(b-a)*(1-(1-weightX)*(1-weightY))
        eligible=mask&crossing
        edge=np.clip(1-2*np.minimum(dx,dy),0,1)
        pos=orig+(pos-orig)*edge*np.clip(1/q2-1,0,1)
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

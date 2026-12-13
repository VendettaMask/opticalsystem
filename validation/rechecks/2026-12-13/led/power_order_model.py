"""Meridional prescription and independent optical calculation. No saved powers or traces."""
import math
import json
from pathlib import Path
from mpmath import mp

mp.dps=80
D=mp.mpf
here=Path(__file__).resolve().parent
root=here.parents[3]
entries=json.loads((root/'src/OpticalSystemDesign.Core/Materials/Data/autolens-e58-materials.json').read_bytes(),
                   parse_float=D)['Entries']
raw=next(e for e in entries if e['Name']=='pmma' and e['Catalog']=='MISC')
assert raw['Formula']==1
lens=(root/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/led_model.ZMX').read_text('utf-16')
parts=[]
for line in lens.splitlines():
    a=line.split()
    if not a:continue
    if a[0]=='WAVM' and a[1]=='1':wave=D(a[2])
    if a[0]=='NSOH':
        if len(parts)==3:break
        parts.append({})
    if a[0]=='NSOD':parts[-1][int(a[1])]=D(a[2])
    if a[0]=='NSOP':parts[-1]['z']=D(a[3])
body,die,emitter=parts
index=mp.sqrt(sum(a*wave**i for a,i in zip(raw['Coefficients'],(0,2,-2,-4,-6,-8),strict=True)))
assert body[6]==-body[8] and body[3]==body[8] and body[7]==die[7]==0
mirror=mp.mpc('0.7','7')

def launch(k):
    x,y,z=k
    d=mp.sqrt(y*y+z*z)
    b=D('.8')*mp.exp(mp.j*mp.pi/4)
    return (D('.6')*d,(b*z-D('.6')*x*y)/d,(-b*y-D('.6')*x*z)/d)


def carrier(mode,opl,wl):
    if mode=='analytic':return mp.mpc(1)
    if mode=='shifted-sine-80digit':
        a=2*mp.pi*opl/wl
        return mp.mpc(mp.sin(a+mp.pi/2),mp.sin(a))
    a=math.tau*float(opl)/float(wl)
    if mode=='opl-remainder':
        a=math.tau*math.remainder(float(opl),float(wl))/float(wl)
    if mode.startswith('shifted-sine'):
        # Diagnostic for loss of orthogonality in separated quadratures.
        z=complex(math.sin(a+math.pi/2),math.sin(a))
        if mode.endswith('-unit'):z/=abs(z)
    else:
        z=complex(math.cos(a),math.sin(a))
    return mp.mpc(z)


def advance(pt,k,t):
    return tuple(a+t*b for a,b in zip(pt,k))


def sphere(pt,k,zc,radius):
    # Positive far root for these inside-to-outside intersections.
    r,z=pt
    dot=r*k[0]+(z-zc)*k[1]
    t=-dot+mp.sqrt(dot*dot-r*r-(z-zc)**2+radius*radius)
    point=advance(pt,k,t)
    normal=(point[0]/radius,(point[1]-zc)/radius)
    assert t>0
    return point,normal,t


def boundary(k,normal,metal):
    ci=abs(sum(a*b for a,b in zip(k,normal)))
    n2=mirror if metal else D(1)
    ct=mp.sqrt(1-(index/n2)**2*(1-ci*ci))
    rs=(index*ci-n2*ct)/(index*ci+n2*ct)
    rp=(n2*ci-index*ct)/(n2*ci+index*ct)
    if metal:return rs,rp
    return mp.sqrt(1-abs(rs)**2),mp.sqrt(1-abs(rp)**2)


def led(angle,azimuth,shift=D(0)):
    t=mp.radians(angle);p=mp.radians(azimuth)
    k=mp.sin(t),mp.cos(t)
    e=launch((k[0]*mp.cos(p),k[0]*mp.sin(p),k[1]))
    s=-mp.sin(p)*e[0]+mp.cos(p)*e[1]
    v=mp.cos(p)*e[0]*k[1]+mp.sin(p)*e[1]*k[1]-k[0]*e[2]
    assert abs(abs(s)**2+abs(v)**2-1)<D('1e-70')
    pos=advance((D(0),emitter['z']),k,shift)
    legs=[]
    if k[1]<0:
        pos,n,t=sphere(pos,k,die['z']+die[5]+die[6],die[6])
        assert pos[0]<die[8]
        legs.append((pos,t*index,boundary(k,n,True)))
        dot=k[0]*n[0]+k[1]*n[1]
        k=tuple(a-2*dot*b for a,b in zip(k,n))
    centre=body['z']+body[5]+body[6]
    if k[0]>0 and pos[1]+(body[3]-pos[0])*k[1]/k[0]<centre:
        t=(body[3]-pos[0])/k[0]
        pos,n=advance(pos,k,t),(D(1),D(0))
    else:pos,n,t=sphere(pos,k,centre,-body[6])
    legs.append((pos,t*index,boundary(k,n,False)))
    return (s,v),legs

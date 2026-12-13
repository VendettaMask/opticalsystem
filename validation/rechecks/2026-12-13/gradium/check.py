import json,math
j=json.load(open('src/OpticalSystemDesign.Core/Materials/Data/gradium-catalog.json'));f=j["Families"]["GSF"];v=j["Profiles"]["G41SFN"]
def disp(z):
 n=sum(a*(z/v["Thickness"])**i for i,a in enumerate(v["Coefficients"]))
 dn=sum(i*a*(z/v["Thickness"])**(i-1)/v["Thickness"] for i,a in enumerate(v["Coefficients"]))
 def P(u):return sum(a*n**i for i,a in enumerate(u))
 def D(u):return sum(i*a*n**(i-1) for i,a in enumerate(u))
 pairs=list(zip(f['K'],f['L']))
 c=.55**2-.58756**2
 N=math.sqrt(n*n+sum(c*P(k)/(.55**2-P(l)) for k,l in pairs))
 d1=sum(c*D(k)/(.55**2-P(l)) for k,l in pairs)
 d2=sum(c*P(k)*D(l)/(.55**2-P(l))**2 for k,l in pairs)
 return N,dn,(2*n+d1+d2)/(2*N),n,d1,d2
for s in json.load(open('validation/rechecks/2026-12-13/gradium/native.json',encoding='utf8'))['sets']:
 r=s['rays'][0]['hits'];off=1 if s['name']=='original' else 1.1
 for mode in ('analytical','native-transport'):
  def F(z):
   N,dn,d,n,d1,d2=disp(z)
   return dn*(d*N if mode=='analytical' else n+(d1-d2)/2)
  err=[]
  for i in range(3,len(r)-2):
   q=r[i];p=r[i-1];z=p['z']-10+off
   n1=disp(z)[0]
   n2=disp(q['z']-10+off)[0]
   step=(q['x']-p['x'])/p['l']/n1
   h=step
   mom=p['n']*n1
   f0=F(z)
   f1=F(z+h*mom/2+h*h/8*f0)
   f2=F(z+h*mom+h*h/2*f1)
   val=(mom+h*(f0+4*f1+f2)/6)/n2
   err.append(val-q['n'])
  print(s['name'],mode,max(map(abs,err)))

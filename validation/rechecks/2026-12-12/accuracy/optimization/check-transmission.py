"""Independently compare alternate AGF IT interpolation models with axial transmission."""
from pathlib import Path
from bisect import bisect
import json,struct,math,hashlib
out=Path(__file__).resolve().parent
cat=Path.home()/'Documents/Zemax/Glasscat/SCHOTT.AGF'
tables={}
for line in cat.read_text(encoding='latin-1').splitlines():
    fields=line.split()
    if not fields:continue
    if fields[0]=='NM':name=fields[1];tables[name]=[]
    if fields[0]=='IT' and float(fields[1])>0:tables[name].append(list(map(float,fields[1:4])))
def f32(x):return struct.unpack('f',struct.pack('f',x))[0]
def calculate(table,w,convert,mode):
    data=sorted([[convert(x) for x in t] for t in table])
    i=bisect([r[0] for r in data],w)
    a,u,d=data[i-1];b,v,e=data[i]
    f=(w-a)/(b-a)
    if mode=='permm':return math.exp(((1-f)*math.log(u)/d+f*math.log(v)/e)*5)
    if d!=e: raise ValueError('Samples use different reference thicknesses')
    return ((1-f)*u+f*v)**(5/d)
report=dict(sha256=hashlib.sha256(cat.read_bytes()).hexdigest(),errors=[])
for r in json.loads((out/'native-transmission.json').read_text()):
    t=tables[r['glass']]
    row=dict(glass=r['glass'],wave=r['wave'],native=r['ratio'])
    for mode in ('permm','transmission'):
        for converter in (float,f32):
            key=mode+'_'+converter.__name__
            estimate=calculate(t,r['wave'],converter,mode)
            row[key]=abs(estimate-r['ratio'])
    report['errors'].append(row)
for key in list(row)[3:]:
    print(key,max(e[key] for e in report['errors']),sum(1 for e in report['errors'] if e[key]<=1e-10))
(out/'transmission-models.json').write_text(json.dumps(report,indent=2)+'\n',encoding='utf8')

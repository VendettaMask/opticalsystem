"""Read full grids, without masking or normalizing either image."""
from pathlib import Path
from statistics import mean, stdev
import math,json
base=Path(__file__).resolve().parent
def read(name):return json.loads((base/(name+'.json')).read_bytes())
def write(name,data):(base/(name+'.json')).write_text(json.dumps(data,indent=2),encoding='utf-8')
def stats(c,z,width):
    assert len(c)==len(z)
    diff=[abs(a-b)for a,b in zip(c,z)]
    i=diff.index(max(diff))
    return dict(count=len(z),native=math.fsum(z),core=math.fsum(c),bias=math.fsum(c)-math.fsum(z),mae=mean(diff),
                max=diff[i],x=i%width,y=i//width,nativeAtMax=z[i],coreAtMax=c[i])
runs=read('repeat')['cases']
reference=read('report')['cases']
table={}
for k,case in reference.items():
    f=read(k+'-full')
    assert f['SourceSha256'].lower()==case['sha'].lower()
    assert f['rays']==case['full']['launched']
    assert case['full']['success'] and case['full']['errors']==0
    total=0
    rows=[]
    for i,j in enumerate(case['full']['detectors']):
        z=read(k+'-'+j)
        d=f['detectors'][i]
        w=d['PixelsX']
        assert w*d['PixelsY']==len(z)
        total+=sum(z)
        row=dict(id=j)
        for variant in ['flux','allslots','full']:
            c=read(k+'-'+variant)['detectors'][i]['grid']
            row[variant]=stats(c,z,w)
        rows.append(row)
    t=table[k]=dict(rays=f['rays'],balance=f['EnergyBalance'],native=total,detectors=rows)
    if k=='prism':continue
    for variant in ('repeat','fixed'):
        records=runs[k+'-'+variant]['runs']
        assert all(v['success'] and v['errors']==0 and v['launched']==f['rays'] for v in records)
        def distribution(a):return dict(values=a,mean=mean(a),std=stdev(a))
        t[variant]=distribution([sum(d['power']for d in r['detectors'].values())for r in records])
        for row in rows:row[variant]=distribution([r['detectors'][row['id']]['power']for r in records])
write('audit',table)
boundary={}
for row in read('boundary'):
    if row['key'] in ['inter1','inter3','fringes']:continue
    boundary[row['key']]=dict(count=len(row['records']),**{k:max(r[k] for r in row['records'])
                                     for k in ['directionError','fractionError','indexError']})
write('boundary-errors',boundary)
if (base/'rect.json').is_file() and (base/'cube-chord.json').is_file():
    rectangle={}
    for key,case in list(read('rect')['cases'].items())+[('cube',dict(det=[5]))]:
        rows=rectangle[key]=[]
        for i,j in enumerate(case['det']):
            row={}
            for option in ['legacy','chord','active']:
                f=read(key+'-'+('allslots' if key=='cube' and option=='legacy' else option))
                c=f['detectors'][i]
                z=read(f'{key}-{j}')
                row[option]=stats(c['grid'],z,c['PixelsX'])
                if key=='cube':row['fixed-'+option]=stats(c['grid'],read('cube-fixed0-5'),c['PixelsX'])
            rows.append(row)
    write('rectangle-errors',rectangle)
print('Original cases',list(table),'boundary controls',len(boundary),'segments',sum(v['count'] for v in boundary.values()))

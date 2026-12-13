"""Inventory of available original pure NSC analysis budgets. No inference from layout counts."""
import hashlib,csv,json,re
from pathlib import Path
base=Path(__file__).resolve().parent
catalog=base.parent/'catalog.csv'
repo=base.parents[3]
assets=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'
cases={}
for idx,entry in enumerate(csv.DictReader(catalog.read_text(encoding='utf-8-sig').splitlines()),1):
    if entry['mode']!='NSC':continue
    data=(assets/entry['file']).read_bytes()
    assert hashlib.sha256(data).hexdigest().upper()==entry['sha256']
    text=data.decode('utf16' if data[:2]==b'\xff\xfe' else 'utf-8-sig')
    rows=[line.strip().split() for line in text.splitlines() if line.strip()]
    objects=[]
    for line in rows:
        if line[0]=='NSOH':objects.append(dict(type=line[1][4:],par={},props=[]))
        elif line[0]=='NSOD':objects[-1]['par'][int(line[1])]=float(line[2])
        elif line[0]=='NSOP':objects[-1]['pose']=line[1:]
        elif line[0]=='NSCS' and line[1] in ('4','6','7','8','11','23','24','25','37'):objects[-1]['props'].append(line[1:])
    assert len(objects)==int(entry['objects'])
    sources=[o for o in objects if o['type'] in {'SRAY','SRCE','SREC','SELL','SFIL','SIES','VSRE','VSRR','VSRC','SHLX','SOUR','SCIR','SMOD','SRCP','SRCR','SDIO','SRAD','STUB'}]
    case=dict(file=entry['file'],sha=entry['sha256'],layout=int(entry['sourceRays']),editObject=entry['editObject'],
              beforeX=float(entry['beforeX']),afterX=float(entry['afterX']), objects=objects,
              settings=next((r[1:]for r in rows if r[0]=='NSCD'),[]),sourceTypes=[o['type'] for o in sources])
    cases[idx]=case
selected=[17,83,4,8,7,14]
def target(c):return next(j for j,o in enumerate(c['objects'],1)if o['type'] not in c['sourceTypes'])
if __name__=='__main__':
    (base/'cases.json').write_text(json.dumps([dict(id=i,file=cases[i]['file'],target=target(cases[i]),before=cases[i]['beforeX'],after=cases[i]['afterX']) for i in selected],indent=2))
    for idx,case in cases.items():
        print(idx,case['file'].split('/')[-1][:34],case['layout'],' '.join(i['type']+(':'+str(int(i['par'][2]))if i['type']in case['sourceTypes'] else '')for i in case['objects'])[:90])


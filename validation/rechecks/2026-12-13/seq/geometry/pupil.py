from pathlib import Path
import json,decimal
g=Path(__file__).resolve().parent
read=lambda path:json.loads((g/path).read_bytes())
before=read('pupil-before.json')
decimal.getcontext().prec=80
D=decimal.Decimal
def calculate(s):
    assert s['stop']==1 and s['thickness'][0]=='Infinity'
    def trace(y,u):
        n=D(s['material'][0])
        for target,r,t in zip(s['material'][1:],s['radius'][1:],s['thickness'][1:]):
            ni=D(target)
            power=(ni-n)/D(r) if r else D(0)
            u=(u*n-y*power)/ni
            y+=D(t)*u
            n=ni
        return y,u
    a,c=trace(D(s['h0']),D(0))
    b,d=trace(D(0),D(1))
    pupil=-b/d
    diameter=2*(a+pupil*c)
    return dict(zMm=str(pupil),diameterMm=str(diameter),originalAbsErrorMm=str(abs(D(s['pd'])-diameter)),invariantAbsErrorMm=str(abs(D(s['invariant'])-diameter)))
report={k:calculate(s) for k,s in before.items() if k!='assembly' and 'h0' in s}
if (g/'pupil-after.json').is_file():
    after=read('pupil-after.json')
    assert set(before)==set(after)
    for key in before:
        if key=='assembly':continue
        a,b=before[key],after[key]
        if key in report:
            assert b['pd']==a['invariant']
            assert abs(D(b['pd'])-D(report[key]['diameterMm']))<D('1e-22')
            report[key]['afterMm']=b['pd']
        else:assert a==b
(g/'pupil-control.json').write_text(json.dumps(report,indent=2))

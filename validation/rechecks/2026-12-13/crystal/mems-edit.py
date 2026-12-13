"""Control of the real editor's all-state-zero edit and the native angles after saving."""
import native
from native import *
def probe(s,text,tmp,ref):
    src=next(assets.parent.rglob('MEMS device.zmx'))
    pp=tmp/'base.ZMX';pp.write_bytes(src.read_bytes())
    settings=list(map(float,re.search(r'NSCD [^\r\n]+',decode(pp.read_bytes()))[0].split()[1:]))
    assert s.LoadFile(str(pp),False)
    native.here=here/'mems'
    report=dict(version=ref['zosVersion'],sha=sha(src),cases={})
    out=tmp/'edit.ZMX'
    for k in ['edited','reopened']:
        if k=='edited':
            o=s.NCE.GetObjectAt(2)
            o.GetObjectCell(api.Editors.NCE.ObjectColumn.Par10).IntegerValue=0
            s.SaveAs(str(out))
        else:
            s.New(False);assert s.LoadFile(str(out),False)
        o=s.NCE.GetObjectAt(2)
        report['cases'][k]=dict(angles=[o.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i))).DoubleValue for i in (5,6,7,8)],
                                states=o.GetObjectCell(api.Editors.NCE.ObjectColumn.Par10).IntegerValue,
                                full=trace(s,tmp,k,settings,1,0,[6,7,8]))
        dump('edit',report)
if __name__=='__main__':run(probe)

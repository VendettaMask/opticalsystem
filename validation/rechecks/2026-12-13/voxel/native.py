from pathlib import Path
import sys,struct,time,tempfile,gzip
base=Path(__file__).resolve().parent
sys.path.insert(0,str(base.parent/'led-total'))
from capture import *
source=next((assets/'Miscellaneous').glob('Voxel detector for*'))
def record(key,d): (base/(key+'.json')).write_text(json.dumps(d,indent=2,ensure_ascii=False),encoding='utf8')
def probe(app,s,tmp):
    file=tmp/'voxel.zmx'
    file.write_bytes(source.read_bytes())
    assert s.LoadFile(str(file),False)
    z=s.NCE
    methods=[str(x)for x in z.GetType().GetMethods()if 'Detector' in x.Name or 'Voxel' in x.Name]
    data=dict(sha=sha(source),version=[app.ZOSMajorVersion,app.ZOSMinorVersion],methods=methods,objects={})
    for i in range(1,7):
        o=z.GetObjectAt(i)
        data['objects'][i]=dict(info=properties(o),parameters=properties(o.ObjectData),description=[(str(c),str(o.GetObjectCell(System.Enum.ToObject(api.Editors.NCE.ObjectColumn,int(c))).Header))for c in []])
    record('api',data)
    print(methods,flush=True)
    for i in [1,2]: z.GetObjectAt(i).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue=256
    p=tmp/'first.ZRD'
    t=s.Tools.OpenNSCRayTrace()
    try:
        t.SplitNSCRays=False;t.UsePolarization=False;t.ScatterNSCRays=False;t.IgnoreErrors=True
        t.SaveRays=True;t.SaveRaysFile=p.name;t.ZRDFormat=System.Enum.Parse(t.ZRDFormat.GetType(),'UncompressedFullData')
        t.ClearDetectors(0);t.RunAndWaitForCompletion()
        record('trace',properties(t))
    finally:t.Close()
    record('first',examine(s,p,80))
    (base/'first.gz').write_bytes(gzip.compress(p.read_bytes()))
if __name__=='__main__':run(probe)

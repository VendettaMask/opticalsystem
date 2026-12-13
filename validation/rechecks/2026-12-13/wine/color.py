from pathlib import Path
import json,sys,hashlib,shutil
here=Path(__file__).resolve().parent
sys.path.insert(0,str(here.parent/'boolean-scatter'))
from common import api,System,assets,decode,sha,properties
source=next(assets.rglob('*Wineglass*.ZMX'))
raw=source.read_bytes()
folder=here/'bin'
folder.mkdir(exist_ok=True)
def capture(app,case):
    f=folder/(case+'.zmx')
    text=decode(raw)
    if case.startswith('edited'):
        text=text.replace('4.548656525538E+00','4.650000000000E+00')
        assert text!=decode(raw)
    f.write_bytes(raw if case.startswith('original') else text.encode('utf-16'))
    s=app.PrimarySystem
    assert s.LoadFile(str(f),False)
    n=s.NCE
    assert n.NumberOfObjects==5
    q=n.GetObjectAt(4)
    print(properties(q.SourcesData),flush=True)
    result=dict(name=case,sha=sha(f),source=sha(source),properties=properties(q.SourcesData),objects=[])
    for i in range(1,6):
        obj=n.GetObjectAt(i)
        row=dict(index=i,type=str(obj.Type),name=obj.Comment,sourceRef=obj.RefObject,parameters=[])
        for j in range(1,13):
            c=obj.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(j)))
            row['parameters'].append([c.Header,str(c.Value)])
        result['objects'].append(row)
    t=s.Tools.OpenNSCRayTrace()
    try:
        t.SplitNSCRays=False;t.ScatterNSCRays=False;t.UsePolarization=False;t.IgnoreErrors=case.endswith('-full')
        t.SaveRays=False
        t.ZRDFormat=System.Enum.Parse(t.ZRDFormat.GetType(),'UncompressedFullData')
        t.ClearDetectors(0)
        t.RunAndWaitForCompletion()
        result.update(ignore=bool(t.IgnoreErrors),success=t.Succeeded,errors=t.DeadRayErrors,message=str(t.ErrorMessage))
        print(case,t.Succeeded,t.ErrorMessage,t.DeadRayErrors,flush=True)
    finally:t.Close()
    import gzip,struct,math
    grid=[]
    for i in range(1,501*501+1):
        ok,v=n.GetColorDetectorData(5,i,False,1,0,0,0.)
        assert ok
        grid.append(float(v))
    (here/(case+'-native.bin.gz')).write_bytes(gzip.compress(struct.pack('<251001d',*grid),mtime=0))
    result['flux']=math.fsum(grid)
    print('power',result['flux'])
    (here/(case+'-color.json')).write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding='utf8')
if __name__=='__main__':
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        for case in sys.argv[1:] or ['original-full','edited-full']:capture(app,case)
    finally:
        if app:app.CloseApplication()
    assert raw==source.read_bytes()

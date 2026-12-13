"""Direct cone controls. Preserve or increase the number of launches. No ray database, detached copies."""
from inventory import *
import sys,gzip,tempfile
sys.path.insert(0,str(base.parent/'boolean-scatter'))
from common import api,sha,System
def run(s,folder,idx):
    c=cases[idx]; i,k=(1,9)if idx==6 else(3,4)
    clone=folder/f'point{idx}.zmx';source=assets/c['file'];clone.write_bytes(source.read_bytes())
    assert sha(clone).upper()==c['sha']
    assert s.LoadFile(str(clone),False)
    src=s.NCE.GetObjectAt(i);det=s.NCE.GetObjectAt(k)
    def par(obj,j):return obj.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(j)))
    half=par(src,6).DoubleValue
    n=par(src,2).IntegerValue
    assert n==c['objects'][i-1]['par'][2]
    if idx==6:
        det.YPosition=0.;det.ZPosition=5.
    assert det.ZPosition==5 and det.YPosition==0
    width=par(det,1).DoubleValue
    px=par(det,3).IntegerValue
    assert width==par(det,2).DoubleValue and px==par(det,4).IntegerValue
    output=[]
    for count,fixed in ((n,False),(n+10007,False),(n+30011,True)):
        par(src,2).IntegerValue=count
        if fixed:par(src,4).IntegerValue=1
        assert par(src,2).IntegerValue==count
        tool=s.Tools.OpenNSCRayTrace()
        try:
            tool.IgnoreErrors=False;tool.SaveRays=False;tool.SplitNSCRays=c['settings'][7]=='1'
            tool.UsePolarization=c['settings'][9]=='1';tool.ScatterNSCRays=c['settings'][8]=='1'
            tool.ClearDetectors(0);tool.RunAndWaitForCompletion()
            assert tool.Succeeded and tool.DeadRayErrors==0 and tool.Progress==100
        finally:tool.Close()
        grid=[float(p)for p in s.NCE.GetAllDetectorDataSafe(k,0)]
        print(idx,half,count,fixed,sum(grid),flush=True)
        output.append(dict(count=count,width=width,half=half,px=px,distance=5,fixed=fixed,grid=grid))
    assert sha(clone)==sha(source)
    return output
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    assert app is not None and app.IsValidLicenseForAPI
    app.ShowChangesInUI=False
    with tempfile.TemporaryDirectory(dir=base/'temp')as tmp:
        rows={i:run(app.PrimarySystem,Path(tmp),i)for i in [106,6]}
        (base/'point-native.json.gz').write_bytes(gzip.compress(json.dumps(rows).encode(),mtime=0))
finally:
    if app is not None:app.CloseApplication()

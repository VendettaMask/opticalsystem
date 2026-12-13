"""Uncompressed native source directions recorded from an independent working copy."""
import struct,mmap,sys,hashlib,tempfile,json
from pathlib import Path
here=Path(__file__).resolve().parent
sys.path.insert(0,str(here.parent/'boolean-scatter'))
from common import api,System,sha,assets
source=assets/'Sources/Projector Modeled Using an IES Data File.ZMX'
ies=assets/'Objects/Sources/IESNA/Projector.ies'
label='original'
(here/'bin'/'temp').mkdir(parents=True,exist_ok=True)
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    assert app and app.IsValidLicenseForAPI
    app.ShowChangesInUI=False
    sysdir=Path(app.ZemaxDataDir)
    with tempfile.TemporaryDirectory(dir=here/'bin'/'temp') as tmp:
        tmp=Path(tmp)
        lens=tmp/'system.zmx';lens.write_bytes(source.read_bytes())
        s=app.PrimarySystem;assert s.LoadFile(str(lens),False)
        n=s.NCE
        assert n.GetObjectAt(1).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue==1_000_000
        native=sysdir/'Objects/Sources/IESNA/Projector.ies'
        assert sha(native)==sha(ies)
        out=dict(sha=sha(lens),asset=sha(native),version=[app.ZOSMajorVersion,app.ZOSMinorVersion])
        t=s.Tools.OpenNSCRayTrace()
        try:
            t.SplitNSCRays=t.ScatterNSCRays=t.UsePolarization=t.IgnoreErrors=False
            t.SaveRays=True
            t.SaveRaysFile='source.zrd'
            t.ZRDFormat=System.Enum.Parse(t.ZRDFormat.GetType(),'UncompressedFullData')
            t.ClearDetectors(0);t.RunAndWaitForCompletion()
            out.update(total=t.GetTotalRayEnergy(),status=t.Succeeded,dead=t.DeadRayErrors)
            assert t.RayMultiplier==1 and t.Succeeded
        finally:t.Close()
        ok,power=n.GetDetectorData(2,0,0,0.)
        assert ok
        out['power']=power
        print(out,flush=True)
        with (tmp/'source.zrd').open('rb') as handle,mmap.mmap(handle.fileno(),0,access=mmap.ACCESS_READ) as data,(here/'bin'/(label+'.bin')).open('wb') as f:
            version,cap=struct.unpack_from('<ii',data)
            assert version==2005
            i=8;rays=0
            while i<len(data):
                count=struct.unpack_from('<i',data,i)[0]
                i+=4
                assert 0<count<=cap
                f.write(data[i+80:i+104])
                f.write(data[i+136:i+144])
                i+=240*count;rays+=1
            assert i==len(data)
        out.update(rays=rays,launchSha=sha(here/'bin'/(label+'.bin')))
        assert sha(lens)==sha(source)
        (here/(label+'.json')).write_text(json.dumps(out,indent=2)+'\n')
finally:
    if app:app.CloseApplication()
    print('CLOSED')

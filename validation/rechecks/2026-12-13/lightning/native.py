"""Ordinary nonsequential tracing only. Do not apply or evaluate the native merit function."""
from pathlib import Path
import sys,time,json,re,hashlib,tempfile,struct,math
base=Path(__file__).resolve().parent
sys.path.insert(0,str(base.parent/'boolean-scatter'))
from common import *
files=sorted((assets/'LightningTrace').glob('Lightning Trace *.ZMX'))
def dump(name,v):(base/(name+'.json')).write_text(json.dumps(v,indent=2,ensure_ascii=False),encoding='utf-8')
def metadata(s):
    e=s.MFE
    out=dict(objects=s.NCE.NumberOfObjects,operands=e.NumberOfOperands,merit=[])
    for i in range(1,e.NumberOfOperands+1):
        o=e.GetOperandAt(i)
        out['merit'].append([str(o.Type)]+[float(v) if math.isfinite(v) else None for v in (o.Target,o.Weight)])
    out['wavelengths']=[s.SystemData.Wavelengths.GetWavelength(i).Wavelength for i in range(1,s.SystemData.Wavelengths.NumberOfWavelengths+1)]
    out['environment']=properties(s.SystemData.Environment)
    return out
def doTrace(s,key,settings):
    n=s.NCE
    src=n.GetObjectAt(1)
    det=n.GetObjectAt(n.NumberOfObjects)
    names=api.Editors.NCE.ObjectColumn
    count=src.GetObjectCell(names.Par2).IntegerValue
    nx,ny=[det.GetObjectCell(c).IntegerValue for c in (names.Par3,names.Par4)]
    start=time.perf_counter()
    t=s.Tools.OpenNSCRayTrace()
    try:
        t.SplitNSCRays=bool(settings[7]); t.ScatterNSCRays=bool(settings[8]);t.UsePolarization=bool(settings[9]);t.IgnoreErrors=False
        t.SaveRays=False;t.ClearDetectors(0);t.RunAndWaitForCompletion()
        entry=dict(detector=n.NumberOfObjects,nx=nx,ny=ny,halfWidth=det.GetObjectCell(names.Par1).DoubleValue,configured=count,seconds=time.perf_counter()-start,
            success=t.Succeeded,errors=t.DeadRayErrors,message=str(t.ErrorMessage),source=t.GetTotalRayEnergy(),split=t.SplitNSCRays,scatter=t.ScatterNSCRays,polar=t.UsePolarization)
    finally:t.Close()
    values=[float(v) for v in n.GetAllDetectorDataSafe(n.NumberOfObjects,0)]
    assert len(values)==nx*ny
    entry['power']=sum(values)
    entry['nonzero']=sum(v!=0 for v in values)
    import gzip
    raw=struct.pack('<%sd'%len(values),*values)
    entry['sha']=hashlib.sha256(raw).hexdigest()
    (base/(key+'.bin.gz')).write_bytes(gzip.compress(raw,mtime=0))
    print(key,entry,flush=True)
    return entry
def run_cases(app,s,tmp):
    result=dict(version=[app.ZOSMajorVersion,app.ZOSMinorVersion],cases={})
    for key,src in zip(('demo','opt'),files[1:]):
        raw=src.read_bytes();text=decode(raw)
        settings=list(map(float,re.search(r'NSCD [^\r\n]+',text)[0].split()[1:]))
        entry=result['cases'][key]=dict(file=src.name,sha=sha(src),settings=settings)
        pp=tmp/(key+'.ZMX');pp.write_bytes(raw)
        assert s.LoadFile(str(pp),False)
        entry['initial']=metadata(s);dump('native',result)
        print(key,entry['initial']['merit'][:7],flush=True)
        for phase in ('original','edited','reopened'):
            if phase=='edited':
                det=s.NCE.GetObjectAt(s.NCE.NumberOfObjects)
                cell=det.GetObjectCell(api.Editors.NCE.ObjectColumn.Par1)
                cell.DoubleValue*=.9
                saved=tmp/(key+'-edited.ZMX');s.SaveAs(str(saved))
                assert saved.exists()
                back=decode(saved.read_bytes())
                entry['savedTail']=[x.strip()for x in back.splitlines()if x.split(' ')[0] in ('BLNK','DMFS','NSDD','NSLT','OPGT','REAB','REAY','DIVI','TRAC','MNCA','MXCA','MNEA','MNCG','MXCG','MNEG')]
            if phase=='reopened':
                s.New(False);assert s.LoadFile(str(saved),False)
                entry['after']=metadata(s)
            entry[phase]=doTrace(s,'native-'+key+'-'+phase,settings);dump('native',result)
        assert entry['sha']==sha(src)
def execute(fn):
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app is not None and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        with tempfile.TemporaryDirectory() as tmp:fn(app,app.PrimarySystem,Path(tmp))
    finally:
        if app is not None:app.CloseApplication()
if __name__=='__main__':execute(run_cases)

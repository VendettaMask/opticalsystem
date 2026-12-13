"""Independent source-only copies. Preserve the entire SFIL object, including native source properties."""
from pathlib import Path
import tempfile,hashlib,sys,re,json,time
here=Path(__file__).resolve().parent
repo=here.parents[3]
sys.path.insert(0,str(here.parent/'boolean-scatter'))
from common import api,System,assets,decode,sha,properties
obj=here/'obj'
obj.mkdir(exist_ok=True)
paths=[next(assets.rglob(name+'.zmx')) for name in ('Freeform optimization','White LED Phosphor')]
def text(p):return decode(p.read_bytes()).replace('\r\n','\n')
def block(t,kind):return re.search('^  NSOH '+kind+r' .*?(?=^  NSOH |^  POPS |^SURF )',t,re.M|re.S)[0]
det=block(text(paths[0]),'NSC_DETE')
det=re.sub(r'NSOH .*','NSOH NSC_DETE 0 0 control',det)
det=re.sub(r'NSCS 22 .*','NSCS 22 0 1 0 0 1',det)
det=re.sub(r'NSOP .*','NSOP 0 0 5 0 0 0',det)
det=re.sub(r'(?m)^  NSO[VUWSQO] .*\n','',det)
for i,val in enumerate([11,11,31,31,0,0],1):
    det=re.sub(r'NSOD '+str(i)+' .*',f'NSOD {i} {val} 0 0 1 0 0 ""',det)
def build(p,i):
    t=text(p)
    src=block(t,'NSC_SFIL')
    t=t.split('  NSOH ')[0]+src+det+'  POPS '+t.split('  NSOH ')[-1].split('  POPS ',1)[1].split('BLNK')[0]+'MNUM 1 1\nMOFF   0   1 "" 0 0 0 1 1 0 0.0 "" 0\n'
    assert block(t,'NSC_SFIL')==src and t.count('NSOH ')==2
    f=obj/f'control{i}.zmx';f.write_bytes(t.encode('utf-16'))
    return f
def inspect(s,idx,folder,file):
    assert s.LoadFile(str(file),False)
    n=s.NCE
    assert n.NumberOfObjects==2
    source=n.GetObjectAt(1)
    data=dict(sfile=sha(file),source=source.Comment,properties={},original=sha(paths[idx]))
    for k in dir(source):
        if 'Source' in k and not k.startswith('_'):
            try:data['properties'][k]=properties(getattr(source,k))
            except Exception:pass
    print(idx,flush=True)
    tr=s.Tools.OpenNSCRayTrace()
    try:
        tr.SplitNSCRays=False;tr.ScatterNSCRays=idx==1;tr.UsePolarization=False;tr.IgnoreErrors=False
        tr.SaveRays=True;tr.SaveRaysFile=f'control{idx}.zrd'
        tr.ZRDFormat=System.Enum.Parse(tr.ZRDFormat.GetType(),'UncompressedFullData')
        tr.ClearDetectors(0);tr.RunAndWaitForCompletion()
        data.update(success=tr.Succeeded,errors=tr.DeadRayErrors,message=str(tr.ErrorMessage))
        assert tr.Succeeded,data
    finally:tr.Close()
    ok,value=n.GetDetectorData(2,0,0,0.)
    assert ok
    data['power']=value
    data['zrdbytes']=(folder/f'control{idx}.zrd').stat().st_size
    print('zrdsize',data['zrdbytes'],flush=True)
    (obj/f'header{idx}.bin').write_bytes((folder/f'control{idx}.zrd').open('rb').read(1024))
    data['grid']=[float(v) for v in n.GetAllDetectorDataSafe(2,0)]
    print('total',value,sum(data['grid']),len(data['grid']),flush=True)
    import mmap,struct
    with (folder/f'control{idx}.zrd').open('rb') as handle,mmap.mmap(handle.fileno(),0,access=mmap.ACCESS_READ) as mem:
        assert struct.unpack_from('<i',mem,0)[0]==2005
        off=8; launched=hits=0; flux=detflux=0.
        while off<len(mem):
            nseg=struct.unpack_from('<i',mem,off)[0]
            assert 2<=nseg<=3
            val=struct.unpack_from('<d',mem,off+4+40+12*8)[0]
            launched+=1;flux+=val
            if struct.unpack_from('<i',mem,off+4+240+8)[0]==2:
                hits+=1;detflux+=val
            off+=4+nseg*240
        assert off==len(mem)
        print(launched,hits,flux,detflux,flush=True)
        data.update(launches=launched,hits=hits,watts=flux,detectorWatts=detflux)
    reader=s.Tools.OpenRayDatabaseReader()
    try:
        reader.ZRDFile=str(folder/f'control{idx}.zrd');reader.RunAndWaitForCompletion()
        z=reader.GetResults()
        def method(name):
            m=next(m for m in z.GetType().GetMethods() if m.Name==name);p=m.GetParameters()
            return getattr(z,name),[System.Activator.CreateInstance(v.ParameterType.GetElementType()) for v in p],{v.Name:i for i,v in enumerate(p,1)}
        readRay,pRay,fields=method('ReadNextResult')
        readSeg,pSeg,seg=method('ReadNextSegmentFull')
        launches=[];print(fields,seg,flush=True)
        for j in range(64):
            ray=readRay(*pRay)
            if not ray[0]:break
            a=readSeg(*pSeg)
            assert a[0]
            launches.append([a[seg[k]] for k in ['x','y','z','l','m','n','intensity']]+[ray[fields['wlUM']]])
            for _ in range(ray[fields['numSegments']]-1):readSeg(*pSeg)
        (obj/f'launch{idx}.json').write_text(json.dumps(launches))
        print(launches[:2],flush=True)
    finally: reader.Close()
    return data
controls=[build(p,i) for i,p in enumerate(paths)]
if '--extract' in sys.argv:sys.exit()
ids=lambda:[p.Id for p in System.Diagnostics.Process.GetProcessesByName('OpticStudio')]
print('Before',ids(),flush=True)
with tempfile.TemporaryDirectory(dir=obj) as temp:
    folder=Path(temp)
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app is not None and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        print('During',ids(),flush=True)
        result=dict(version=[app.ZOSMajorVersion,app.ZOSMinorVersion],cases=[])
        for i,f in enumerate(controls):
            dat=Path('Objects/Sources/Source Files')/block(text(f),'NSC_SFIL').splitlines()[0].split()[-1]
            assert sha(assets/dat)==sha(Path(app.ZemaxDataDir)/dat)
            result['dat']=sha(assets/dat)
            copy=folder/f.name;copy.write_bytes(f.read_bytes())
            result['cases'].append(inspect(app.PrimarySystem,i,folder,copy))
            (here/'native.json').write_text(json.dumps(result,indent=1),encoding='utf-8')
    finally:
        if app is not None:app.CloseApplication()
        time.sleep(2)
        print('After',ids(),flush=True)

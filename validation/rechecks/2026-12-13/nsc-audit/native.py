"""Strict NSC audit using independent ZOSAPI, throwaway copies and full precision ZRD."""
import sys,struct,tempfile,gzip,collections,mmap,time
from inventory import *
sys.path.insert(0,str(base.parent/'boolean-scatter'))
from common import api,System,sha

def tally(path,detectors):
    h=hashlib.sha256()
    source=hashlib.sha256()
    geometry=hashlib.sha256()
    hits=collections.Counter(); powers=collections.Counter(); statuses=collections.Counter()
    rays=segments=0
    preview=[]
    launches=[]
    with path.open('rb') as handle,mmap.mmap(handle.fileno(),0,access=mmap.ACCESS_READ)as data, (base/'temp'/('n-'+path.stem+'.dat')).open('wb')as stream:
        h.update(data)
        version,cap=struct.unpack_from('<ii',data)
        assert version==2005,(version,cap)
        off=8
        while off<len(data):
            count,=struct.unpack_from('<i',data,off);off+=4
            assert 0<count<=cap,(count,cap,off)
            rays+=1
            for j in range(count):
                row=struct.unpack_from('<10i25d',data,off)
                if rays==1:preview.append(row)
                key=str(row[2])+'/'+str(row[3])
                hits[key]+=1;powers[key]+=row[22];statuses[row[0]]+=1
                if j==0:
                    source.update(data[off+56:off+104])
                    launches.append(data[off+56:off+104])
                    origin=row[12:15];sourceid=row[2]
                if row[2] in detectors:
                    stream.write(struct.pack('<ii10d',sourceid,row[2],*origin,*row[12:18],row[22]))
                geometry.update(data[off+8:off+20]);geometry.update(data[off+56:off+104])
                off+=240;segments+=1
        assert off==len(data)
    return dict(sha=h.hexdigest(),version=version,cap=cap,rays=rays,segments=segments,statuses=statuses,
                hits=hits,facePower=powers,sourceXYZLMN=source.hexdigest(),geometry=geometry.hexdigest(),first=preview,
                unorderedSource=hashlib.sha256(b''.join(sorted(launches))).hexdigest())

def trace(s,tmp,key,c):
    n=s.NCE; p=tmp/(key+'.zrd'); params=c['settings']
    assert len(c['objects'])==n.NumberOfObjects
    nr=sum(n.GetObjectAt(i).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue for i in range(1,target(c)))
    assert nr==sum(obj['par'][2]for obj in c['objects'][:target(c)-1])
    status=dict(x=n.GetObjectAt(target(c)).XPosition,count=n.NumberOfObjects,analysis=nr,detectors={})
    t=s.Tools.OpenNSCRayTrace()
    try:
        t.SplitNSCRays=params[7]=='1';t.ScatterNSCRays=params[8]=='1';t.UsePolarization=params[9]=='1'
        t.IgnoreErrors=False
        t.SaveRays=True
        t.SaveRaysFile=p.name
        t.ZRDFormat=System.Enum.Parse(t.ZRDFormat.GetType(),'UncompressedFullData')
        t.ClearDetectors(0);t.RunAndWaitForCompletion()
        status.update(split=t.SplitNSCRays,scatter=t.ScatterNSCRays,polarization=t.UsePolarization,ignoreErrors=t.IgnoreErrors,
                      success=t.Succeeded,progress=t.Progress,sourcePower=t.GetTotalRayEnergy(),dead=t.DeadRayErrors,
                      threshold=t.DeadRayThreshold,message=str(t.ErrorMessage))
    finally:t.Close()
    if p.exists() and p.stat().st_size>8:status['zrd']=tally(p,{j for j,obj in enumerate(c['objects'],1)if obj['type']=='DETE'})
    for i,obj in enumerate(c['objects'],1):
        if obj['type']!='DETE':continue
        ok,w=n.GetDetectorData(i,0,0,0.)
        g=n.GetAllDetectorDataSafe(i,0)
        assert ok
        status['detectors'][i]=dict(power=w,rows=g.GetLength(0),cols=g.GetLength(1),pixels=[float(z)for z in g])
    print(key,status['success'],status['dead'],status['threshold'],status['message'],status.get('zrd',{}).get('rays'),status.get('zrd',{}).get('hits'),{i:r['power']for i,r in status['detectors'].items()},flush=True)
    return status

def case(app,tmp,idx):
    c=cases[idx];s=app.PrimarySystem
    src=assets/c['file']; original=tmp/'original.zmx';edited=tmp/'edited.zmx'
    original.write_bytes(src.read_bytes())
    sample=Path(app.ZemaxDataDir)/'Samples/Non-sequential'/c['file']
    record=dict(id=idx,file=c['file'],sha=sha(src),sampleSha=sha(sample)if sample.is_file()else None,nsCD=c['settings'],
                version=[app.ZOSMajorVersion,app.ZOSMinorVersion])
    assert record['sha'].upper()==c['sha'] and record['sha']==sha(original)
    assert s.LoadFile(str(original),False)
    n=s.NCE
    assert n.GetObjectAt(target(c)).XPosition==c['beforeX']
    for stage in ['original','repeat','edited','reopened']:
        if stage=='edited':
            n.GetObjectAt(target(c)).XPosition=c['afterX']
            assert n.GetObjectAt(target(c)).XPosition==c['afterX']
        if stage=='reopened':
            s.SaveAs(str(edited));record['editedSha']=sha(edited)
            assert s.LoadFile(str(edited),False)
            assert s.NCE.GetObjectAt(target(c)).XPosition==c['afterX']
        record[stage]=trace(s,tmp,str(idx)+stage,c)
    assert sha(src)==record['sha']==sha(original)
    (base/f'native-{idx}.json.gz').write_bytes(gzip.compress(json.dumps(record,separators=(',',':')).encode(),mtime=0))

if __name__=='__main__':
    (base/'temp').mkdir(exist_ok=True)
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app is not None and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        for idx in [int(k)for k in sys.argv[1:]]or selected:
            with tempfile.TemporaryDirectory(dir=base/'temp')as tmp:case(app,Path(tmp),idx)
    finally:
        if app is not None: app.CloseApplication()

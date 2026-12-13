"""Additional regular detector runs without ZRD. Strict mode, original NSCD."""
import sys,gzip,traceback
from inventory import *
extra=[106,24,40,49,6,100,103,66,95,97,21,41,42,55,82,57,86,53,9,10,46,105]
def editobject(i):
    return next(j for j,o in enumerate(cases[i]['objects'],1)if o['type']not in cases[i]['sourceTypes']and not any(p[0]=='4'and p[2]=='1'for p in o['props']))
def trace(s,c,j,diagnosis):
    n=s.NCE;settings=c['settings']
    assert len(c['objects'])==n.NumberOfObjects
    nr=0
    for index,o in enumerate(c['objects'],1):
        if o['type'] in c['sourceTypes']:
            count=n.GetObjectAt(index).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue
            assert count==o['par'][2]
            nr+=count
    result=dict(x=n.GetObjectAt(j).XPosition,count=n.NumberOfObjects,analysis=nr,detectors={})
    tool=s.Tools.OpenNSCRayTrace()
    try:
        tool.SplitNSCRays=settings[7]=='1';tool.ScatterNSCRays=settings[8]=='1';tool.UsePolarization=settings[9]=='1'
        tool.IgnoreErrors=diagnosis;tool.SaveRays=False
        assert tool.RayMultiplier==1
        tool.ClearDetectors(0);tool.RunAndWaitForCompletion()
        result.update(split=tool.SplitNSCRays,scatter=tool.ScatterNSCRays,polarization=tool.UsePolarization,ignoreErrors=tool.IgnoreErrors,
                      success=tool.Succeeded,progress=tool.Progress,sourcePower=tool.GetTotalRayEnergy(),dead=tool.DeadRayErrors,
                      threshold=tool.DeadRayThreshold,message=str(tool.ErrorMessage))
    finally:tool.Close()
    for k,obj in enumerate(c['objects'],1):
        if obj['type']=='DETE':
            ok,total=n.GetDetectorData(k,0,0,0.)
            values=n.GetAllDetectorDataSafe(k,0)
            assert ok
            result['detectors'][k]=dict(power=total,rows=values.GetLength(0),cols=values.GetLength(1),pixels=[float(z)for z in values])
        if obj['type']=='DETC':
            nx=int(obj['par'][3]);ny=int(obj['par'][4]);data=[]
            for pix in range(nx*ny):
                ok,val=n.GetColorDetectorData(k,pix+1,False,1,0,0,0.)
                assert ok
                data.append(val)
            result['detectors'][k]=dict(power=sum(data),rows=ny,cols=nx,pixels=data)
    return result
def measure(app,tmp,i,api,diagnosis=False):
    c=cases[i];j=editobject(i);s=app.PrimarySystem
    raw=assets/c['file'];original=tmp/'original.zmx';edited=tmp/'edited.zmx'
    original.write_bytes(raw.read_bytes())
    sample=Path(app.ZemaxDataDir)/'Samples/Non-sequential'/c['file']
    record=dict(id=i,file=c['file'],sha=sha(raw),sampleSha=sha(sample)if sample.is_file()else None,nsCD=c['settings'],
                version=[app.ZOSMajorVersion,app.ZOSMinorVersion],target=j)
    assert record['sha'].upper()==c['sha'] and record['sha']==sha(original)
    assert s.LoadFile(str(original),False)
    assert s.NCE.GetObjectAt(j).XPosition==c['beforeX']
    for stage in ['original','repeat','edited','reopened']:
        if stage=='edited':
            s.NCE.GetObjectAt(j).XPosition=c['afterX']
            assert s.NCE.GetObjectAt(j).XPosition==c['afterX']
        if stage=='reopened':
            s.SaveAs(str(edited));record['editedSha']=sha(edited)
            assert s.LoadFile(str(edited),False)
            assert s.NCE.GetObjectAt(j).XPosition==c['afterX']
        record[stage]=r=trace(s,c,j,diagnosis)
        print(i,stage,r['analysis'],r['success'],r['progress'],r['dead'],r['threshold'],r['message'],[d['power'] for d in r['detectors'].values()],flush=True)
    assert sha(raw)==record['sha']==sha(original)
    prefix='continued-' if diagnosis else 'native-'
    (base/f'{prefix}{i}.json.gz').write_bytes(gzip.compress(json.dumps(record,separators=(',',':')).encode(),compresslevel=3,mtime=0))
    return any(record[k]['dead'] or not record[k]['success']for k in ['original','repeat','edited','reopened'])
if __name__=='__main__':
    if '--manifest'in sys.argv:
        manifest=[dict(id=i,file=cases[i]['file'],target=editobject(i),before=cases[i]['beforeX'],after=cases[i]['afterX']) for i in extra]
        for c in manifest:
            i=c['id'];assert float(cases[i]['objects'][c['target']-1]['pose'][0])==c['before']
            print(i,c['target'],cases[i]['editObject'])
        (base/'grids.json').write_text(json.dumps(manifest,indent=2))
        sys.exit()
    import tempfile
    sys.path.insert(0,str(base.parent/'boolean-scatter'))
    from common import api,System,sha
    work=[int(v)for v in sys.argv[1:]if v!='--continue']
    assert work and all(i in extra for i in work)
    (base/'temp').mkdir(exist_ok=True)
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app is not None and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        for i in work:
            try:
                more='--continue' in sys.argv
                if not more:
                    with tempfile.TemporaryDirectory(dir=base/'temp')as tmp:more=measure(app,Path(tmp),i,api)
                if more:
                    assert (base/f'native-{i}.json.gz').exists()
                    print('Supplement only, preserve all prior strict results',i,flush=True)
                    with tempfile.TemporaryDirectory(dir=base/'temp')as tmp:measure(app,Path(tmp),i,api,True)
            except Exception:
                (base/f'failure-{i}.txt').write_text(traceback.format_exc(),encoding='utf8');traceback.print_exc()
    finally:
        if app is not None:app.CloseApplication()

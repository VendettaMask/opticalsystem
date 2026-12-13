"""Probe an untouched NSC example and temporary NSCS 4 controls through independent ZOSAPI."""
from pathlib import Path
import sys,tempfile,hashlib,json,re,difflib
out=Path(__file__).resolve().parent
repo=out.parents[3]
assets=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'
source=assets/'Scattering/Importance Sampling Demonstration.ZMX'
ies='Objects/Sources/IESNA/Projector.ies'
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def save(name,data):(out/name).write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf-8')
def properties(obj,depth=1):
    data={}
    for key in sorted(dir(obj)):
        if key.startswith('_') or key in ('Editor','System','Parent','Object','ObjectEditor','TheSystem') or not key[0].isupper():continue
        try:
            item=getattr(obj,key)
            if callable(item):continue
            if isinstance(item,(str,int,bool,float)) or item is None:data[key]=item
            elif item.GetType().IsEnum:data[key]=str(item)
            elif depth and (key.endswith('Data') or key.endswith('Settings')):data[key]=properties(item,depth-1)
        except Exception as error:
            data[key]={'exception':type(error).__name__}
    return data
def decode(data):return data.decode('utf-16') if data[:2]==b'\xff\xfe' else data.decode('utf-8-sig')
def rows(text):return [l.strip() for l in text.splitlines() if l.strip().startswith('NSCS 4 ')]
def capture(name,s):
    n=s.NCE
    nums=[n.GetObjectAt(i).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue for i in (1,5)]
    assert nums==[1000000,1000000]
    tr=s.Tools.OpenNSCRayTrace()
    try:
        tr.SplitNSCRays=True;tr.ScatterNSCRays=True;tr.UsePolarization=True;tr.IgnoreErrors=False
        tr.SaveRays=False;tr.ClearDetectors(0);tr.RunAndWaitForCompletion()
        trace=dict(numRays=nums,succeeded=tr.Succeeded,deadRayErrors=tr.DeadRayErrors,message=str(tr.ErrorMessage),detectors=[])
        assert trace['succeeded'] and not trace['deadRayErrors'],trace
    finally:tr.Close()
    for i in (3,7):
        ok,power=n.GetDetectorData(i,0,0,0.)
        grid=n.GetAllDetectorDataSafe(i,0)
        assert ok and grid.Length==10201
        array=[float(v) for v in grid]
        trace['detectors'].append(dict(index=i,totalPower=power,nonzero=sum(v!=0 for v in array),sumPixels=sum(array),
            maximumPixel=max(array),peakIndex=array.index(max(array)),shape=[grid.GetLength(0),grid.GetLength(1)]))
        (out/f'{name}-{i}.json').write_text(json.dumps(array),encoding='utf-8')
        print(name,i,power,max(array),sum(v!=0 for v in array),flush=True)
    return trace
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    assert app is not None and app.IsValidLicenseForAPI
    app.ShowChangesInUI=False
    assert sha(Path(app.ZemaxDataDir)/ies)==sha(assets/ies)
    report=dict(zosVersion=[app.ZOSMajorVersion,app.ZOSMinorVersion],file=source.name,sourceSha256=sha(source),projectorSha256=sha(assets/ies),cases={})
    s=app.PrimarySystem
    original=source.read_bytes()
    text=decode(original)
    assert rows(text)==['NSCS 4 0 0 0 2 0 0 0 1 0 1']*8
    with tempfile.TemporaryDirectory() as tmp:
        temp=Path(tmp);outputs={};props={}
        for name,bytes_ in [('original',original),('cleared',text.replace('NSCS 4 0 0 0 2 0 0 0 1 0 1','NSCS 4 0 0 0 2 0 0 0 1 0 0').encode('utf-16'))]:
            current=temp/f'{name}.ZMX';current.write_bytes(bytes_)
            assert name!='original' or sha(current)==sha(source)
            if not s.LoadFile(str(current),False):raise RuntimeError(f'Load failed {name}')
            assert s.NCE.NumberOfObjects==8
            print(name, 'loaded',flush=True)
            props[name]={i:properties(s.NCE.GetObjectAt(i)) for i in range(1,9)}
            save(name+'-properties.json',props[name])
            case=dict(inputSha256=sha(current),inputRows=rows(decode(bytes_)))
            report['cases'][name]=case
            saved=temp/(name+'-resaved.zmx')
            s.SaveAs(str(saved))
            output=decode(saved.read_bytes())
            outputs[name]=output
            case.update(resavedRows=rows(output),resavedSha256=sha(saved),
                retained=[l.strip() for l in output.splitlines() if l.strip().startswith(('VERS ','NSCD ','NSCS 24 ','NSCS 2 0 1 ','NSCS 6 '))])
            print(name,case['resavedRows'],flush=True)
            save('capture.json',report)
            if name=='cleared':
                for tag,pair in [('properties',props),('resave',outputs)]:
                    left,right=[(json.dumps(pair[k],ensure_ascii=False,indent=2) if tag=='properties' else pair[k]).splitlines() for k in ('original','cleared')]
                    delta='\n'.join(difflib.unified_diff(left,right,fromfile='original',tofile='cleared',lineterm=''))
                    (out/(tag+'.diff')).write_text(delta,encoding='utf-8')
                    print(tag,delta[:1000],flush=True)
            case['trace']=capture(name,s)
            save('capture.json',report)
    assert original==source.read_bytes()
finally:
    if app is not None:app.CloseApplication()

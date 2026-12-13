"""Read only the local original, make edits in an independent temporary ZOS-API system."""
from pathlib import Path
import tempfile,json,sys,hashlib
out=Path(__file__).resolve().parent
sys.path.insert(0,str(out.parents[3]/'tools/zemax_parity'))
from zosapi_export import load_zosapi, DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
source=Path.home()/'Documents/Zemax/Samples/Non-sequential/Geometry Creation/Boolean Example 1-  basic operations.ZMX'
raw=source.read_bytes()
sha=hashlib.sha256(raw).hexdigest().upper()
assert sha=='4A734F4416B8669A43119745E9032BACB11F8DD0E582AE57A8731F7148D78791'
swap='--swap' in sys.argv
report={'sha':sha,'columns':[],'swap':swap}
def save():
    (out/('native-swapped.json' if swap else 'native.json')).write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf8')
def trace(s,col):
    analysis=s.Analyses.New_Analysis_SettingsFirst(api.Analysis.AnalysisIDM.NSCSingleRayTrace)
    try:
        p=api.Analysis.Settings.RayTracing.IAS_NSCSingleRayTrace(analysis.GetSettings())
        p.Wavelength.SetWavelengthNumber(1);p.RefObject=0
        p.UsePolarization=False;p.SplitNSCRays=False;p.ScatterNSCRays=False
        p.ShowXYZ=True;p.ShowLMN=True;p.ShowNormal=True;p.ShowPath=True
        p.DecimalPrecision=17;p.SaveRaysFile=''
        col['rays']=[]
        for x in (0.,.6,-.6):
            for n in (1.,-1.):
                p.RaySourceX=x;p.RaySourceY=2.5;p.RaySourceZ=-3*n
                p.RaySourceL=0.;p.RaySourceM=0.;p.RaySourceN=n
                analysis.ApplyAndWaitForCompletion()
                data=analysis.GetResults().NSCSingleRayTraceData
                assert data.IsValid
                method=next(m for m in data.GetType().GetMethods() if m.Name=='ReadSegmentFull')
                params=list(method.GetParameters())[1:]
                rays=[]
                for j in range(data.NumberOfSegments+1):
                    r=data.ReadSegmentFull(j,*[System.Activator.CreateInstance(t.ParameterType.GetElementType()) for t in params])
                    if r[0]:
                        rays.append({k.Name:str(v) if k.ParameterType.GetElementType().IsEnum else v for k,v in zip(params,r[1:])})
                col['rays'].append({'x':x,'n':n,'hits':rays})
    finally: analysis.Close()
(out/'build').mkdir(exist_ok=True)
with tempfile.TemporaryDirectory(dir=out/'build') as tmp:
    path=Path(tmp)/source.name
    if swap:
        encoding='utf-16' if raw[:2]==b'\xff\xfe' else 'utf-8-sig'
        text=raw.decode(encoding)
        for op in '+-&^$':
            assert text.count('"a'+op+'b"')==1
            text=text.replace('"a'+op+'b"','"b'+op+'a"')
        path.write_bytes(text.encode(encoding))
    else:path.write_bytes(raw)
    report['copySha']=hashlib.sha256(path.read_bytes()).hexdigest()
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        report['version']=[app.ZOSMajorVersion,app.ZOSMinorVersion]
        s=app.PrimarySystem
        assert s.LoadFile(str(path),False)
        m=s.MCE
        report['count']=m.NumberOfConfigurations
        for z in (1.,1.25):
            if z!=1.: s.NCE.GetObjectAt(2).ZPosition=z
            # The first operand supplies the local frame. Compensate exactly
            # for the parent's axial displacement after reversing the inputs.
            if swap: s.NCE.GetObjectAt(3).ZPosition=z
            for i in range(1,m.NumberOfConfigurations+1):
                m.SetCurrentConfiguration(i)
                objs=[s.NCE.GetObjectAt(k) for k in range(1,s.NCE.NumberOfObjects+1)]
                col={'z':z,'configuration':i,'objects':[dict(name=o.Comment,kind=str(o.Type),xyz=[o.XPosition,o.YPosition,o.ZPosition],faces=o.CoatScatterData.NumberOfFaces) for o in objs]}
                report['columns'].append(col);save()
                try:trace(s,col)
                except Exception as err:col['exception']=str(err)[:500]
                save(); print(i,col['objects'][2],col.get('exception','ok'),flush=True)
    finally:
        if app: app.CloseApplication()
assert source.read_bytes()==raw
report['closed']=True;save()

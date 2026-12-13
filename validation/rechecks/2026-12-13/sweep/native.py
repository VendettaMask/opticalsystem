"""Read only the local original, make edits in an independent temporary ZOS-API system."""
from pathlib import Path
import tempfile,json,sys,hashlib
out=Path(__file__).resolve().parent
sys.path.insert(0,str(out.parents[3]/'tools/zemax_parity'))
from zosapi_export import load_zosapi, DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
source=Path.home()/'Documents/Zemax/Samples/Non-sequential/Geometry Creation/Swept Object Example 1-  a ring lens.ZMX'
raw=source.read_bytes()
sha=hashlib.sha256(raw).hexdigest().upper()
assert sha=='3E7A95C993224047A823A5586C1023EF8F4DA20C9EBCEE634F0D00679F501556'
report={'sha':sha,'sets':[]}
def save():
    (out/'native.json').write_text(json.dumps(report,ensure_ascii=False,indent=2),encoding='utf8')
def cell(o,i):
    return o.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i)))
def describe(o):
    cells=[]
    for i in range(1,20):
        c=cell(o,i)
        cells.append([i,getattr(c,'Header',''),str(c.DataType),str(getattr(c,'Value',''))])
    return dict(name=o.Comment,kind=str(o.Type),xyz=[o.XPosition,o.YPosition,o.ZPosition],mat=o.Material,faces=o.CoatScatterData.NumberOfFaces,cells=cells)
def trace(s,col):
    analysis=s.Analyses.New_Analysis_SettingsFirst(api.Analysis.AnalysisIDM.NSCSingleRayTrace)
    try:
        p=api.Analysis.Settings.RayTracing.IAS_NSCSingleRayTrace(analysis.GetSettings())
        p.Wavelength.SetWavelengthNumber(1);p.RefObject=0
        p.UsePolarization=False;p.SplitNSCRays=False;p.ScatterNSCRays=False
        p.ShowXYZ=True;p.ShowLMN=True;p.ShowNormal=True;p.ShowPath=True
        p.DecimalPrecision=17;p.SaveRaysFile=''
        col['rays']=[]
        import math
        angle=col['angle']
        off=col['offset'];r=col['radius']
        def point(a,u,z):
            t=math.radians(a)
            return [off+(r+u)*math.sin(t),r-20-(r+u)*math.cos(t),z]
        rayspec=[([.45,.2,-3],[0,0,1]),([.45,.2,3],[0,0,-1])]
        for a in [angle/8,angle/2,angle*7/8,-angle/8]:
            for u in [-.77,-.36,0.,.32,.79]:
                for k in [1,-1]:
                    rayspec.append((point(a,u,.5-3*k),[0,0,k]))
            for k in [1,-1]:
                rayspec.append((point(a,0,.5-3*k),[.04,-.05,k*math.sqrt(1-.04**2-.05**2)]))
        for k in [1,-1]:
            t=math.radians(angle/3)
            rayspec.append((point(angle/3,-3*k,.5),[k*math.sin(t),-k*math.cos(t),0]))
        if abs(angle)<360:
            for a,sign in [(0,1),(angle,-1)]:
                t=math.radians(a);sign*=1 if angle>0 else -1
                for k in [1,-1]:
                    d=[sign*k*math.cos(t),sign*k*math.sin(t),0]
                    rayspec.append(([v-9*f for v,f in zip(point(a,0,.5),d)],d))
        for origin,d in rayspec:
                p.RaySourceX,p.RaySourceY,p.RaySourceZ=origin
                p.RaySourceL,p.RaySourceM,p.RaySourceN=d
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
                col['rays'].append({'origin':origin,'d':d,'hits':rays})
    finally: analysis.Close()
(out/'build').mkdir(exist_ok=True)
with tempfile.TemporaryDirectory(dir=out/'build') as tmp:
    path=Path(tmp)/source.name
    path.write_bytes(raw)
    report['copySha']=hashlib.sha256(path.read_bytes()).hexdigest()
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        report['version']=[app.ZOSMajorVersion,app.ZOSMinorVersion]
        s=app.PrimarySystem
        assert s.LoadFile(str(path),False)
        for name,angle,r,off,front,material in [
                ('original',180,20,0,2,''),
                ('edited',-120,22,.25,2.5,''),
                ('whole',360,17,0,2,''),
                ('glass',150,20,0,2,'N-BK7')]:
            if name!='original':
                assert s.LoadFile(str(path),False)
                cell(s.NCE.GetObjectAt(1),1).DoubleValue=front
                o=s.NCE.GetObjectAt(2)
                for i,v in [(11,angle),(3,r),(2,off)]: cell(o,i).DoubleValue=v
                if material: o.Material=material
            col={'name':name,'angle':angle,'radius':r,'offset':off,'front':front,'material':material,
                 'objects':[describe(s.NCE.GetObjectAt(i)) for i in (1,2)]}
            report['sets'].append(col);save()
            trace(s,col);save()
            print(name,len(col['rays']),flush=True)
    finally:
        if app: app.CloseApplication()
assert source.read_bytes()==raw
report['closed']=True;save()



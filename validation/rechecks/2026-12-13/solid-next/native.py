"""Off-screen ZOS API comparison on generated source, STEP and detector cells. Only temporary designs."""
import sys,tempfile,json,shutil,re
from shapes import *
sys.path.insert(0,str(root.parent/'boolean-scatter'))
assets=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'

def design(reference,x=1.25,y=.31,scale=1,material='ABSORB',tilt=0,back=False,ignore=False):
    data=(assets/'Scattering/Tabular BSDF scattering surface.ZMX').read_bytes().decode('utf-16')
    prefix=data.split('  NSOH ')[0]
    suffix=data[data.rindex('  DISZ 0',0,data.index('SURF 2')):]
    prefix=re.sub('NSCD .*','NSCD 100 2000 0 1E-6 5 1E-6 1 0 0 0 0 1 1000000 0 2',prefix)
    def row(kind,name,pose,values,opt='',ignored=False):
        p=' '.join(str(k)for k in pose)
        s=f'  NSOH NSC_{kind} 0 0 {name}\n  NSOA 0 ""\n  NSCS 4 0 {int(ignored)} 0 2 0 0 0 1 0 0\n'+opt+f'  NSOP {p}\n'
        return s+''.join(f'  NSOD {i} {k:.12E} 0 0 1 0 0 ""\n'for i,k in enumerate(values,1) if k is not None)
    source=row('SRAY','',[x,y,6 if back else -2,0,180+tilt if back else tilt,0],[1,1,1,1,0,0,0,0,0])
    solid=row('IMPT',reference,[0,0,0,0,0,0,material],[scale,1,5,5,5,None,None,None,0],'  NSCS 37 0.000000 2 10.000000 0 1 1.000000 0.000000 0\n',ignore)
    detector=lambda z:row('DETE','',[0,0,z,0,0,0,'ABSORB'],[8,8,61,61,0,2,0,0,0,0,0,-90,90,-90,90,0,0])
    return (prefix+source+solid+detector(8)+detector(-4)+suffix).replace('\r\n','\n').replace('\n','\r\n')
def run(s,path,load=True):
    if load:assert s.LoadFile(str(path),False)
    n=s.NCE
    o=n.GetObjectAt(2)
    result=dict(count=n.NumberOfObjects,comment=o.Comment,faces=o.CADData.NumberOfSurfaces,ignore=str(o.TypeData.RaysIgnoreObject),scale=o.ObjectData.Scale)
    print(path.name,result,flush=True)
    if result['faces']<=0:return result
    tr=s.Tools.OpenNSCRayTrace()
    try:
        tr.SplitNSCRays=False;tr.ScatterNSCRays=False;tr.UsePolarization=False;tr.IgnoreErrors=False
        tr.SaveRays=True
        tr.SaveRaysFile=path.with_suffix('.zrd').name
        tr.ZRDFormat=System.Enum.Parse(tr.ZRDFormat.GetType(),'UncompressedFullData')
        tr.ClearDetectors(0);tr.RunAndWaitForCompletion()
        result.update(success=tr.Succeeded,dead=tr.DeadRayErrors,message=str(tr.ErrorMessage))
    finally: tr.Close()
    result.update(detectors=[n.GetDetectorData(i,0,0,0.)[1] for i in (3,4)])
    if not result['success']:return result
    reader=s.Tools.OpenRayDatabaseReader()
    try:
        reader.ZRDFile=str(path.with_suffix('.zrd'));reader.RunAndWaitForCompletion()
        z=reader.GetResults()
        def read(name):
            m=next(m for m in z.GetType().GetMethods() if m.Name==name);p=m.GetParameters()
            vals=getattr(z,name)(*[System.Activator.CreateInstance(v.ParameterType.GetElementType()) for v in p])
            return bool(vals[0]),{v.Name:(str(x) if x is not None and v.ParameterType.GetElementType().IsEnum else x) for v,x in zip(p,vals[1:])}
        ok,ray=read('ReadNextResult')
        assert ok
        result['segments']=[]
        while True:
            ok,seg=read('ReadNextSegmentFull')
            if not ok:break
            result['segments'].append(seg)
        assert not read('ReadNextResult')[0]
    finally:reader.Close()
    return result
trials={'absorb':('Box',{}),'forward':('Box',dict(material='N-BK7',tilt=3)),'mirror':('Box',dict(material='MIRROR',tilt=3)),
        'back':('Box',dict(material='N-BK7',tilt=3,back=True)),'switched':('Box',dict(ignore=True)),
        'unscaled':('Box',dict(x=2.7)),'scaled':('Box',dict(x=2.7,scale=1.5)),
        'flip':('Reverse',dict(material='N-BK7',tilt=3)),
        'notch':('Reentrant',{}),'arm':('Reentrant',dict(x=-1.25)),
        'hole':('Through',dict(x=.25)),'wall':('Through',dict(x=-1.25)),
        'lateral':('Through',dict(x=-.5,tilt=23,material='N-BK7')),
        'rescale':('Box',dict(scale=1.27,material='N-BK7',tilt=3)),
        'map':('Box',dict(material='N-BK7',tilt=3))}
def probe(s,tmp):
    target=tmp/'Objects/CAD Files'
    target.mkdir(parents=True)
    report={}
    for name,(shape,p) in trials.items():
        original=cases/(shape+'.step')
        cad=target/('OSDtest'+name+original.name)
        shutil.copyfile(original,cad)
        mapping=Path(str(cad)+'.ZMN')
        if name=='map':mapping.write_text('1 6\n'+''.join(f'{i} {5-i}\n' for i in range(6)),encoding='utf-16')
        designpath=tmp/(name+'.zmx')
        designpath.write_text(design(str(cad),**p),encoding='utf-16',newline='')
        result=run(s,designpath)
        result['comment']=cad.name
        result['zmn']=mapping.read_text(encoding='utf-16') if mapping.exists() else None
        (root/'temp'/(name+'.zmx')).write_text(design(original.name,**p),encoding='utf-16',newline='')
        if result['faces']==0:
            print('API paths',[(type(obj).__name__,[str(m) for m in obj.GetType().GetMethods() if any(t in m.Name for t in ['Project','FileName','Path','Directory','ImportCAD'])]) for obj in [s,s.NCE,s.NCE.GetObjectAt(2).ObjectData]],flush=True)
            raise ValueError('synthetic geometry not found')
        report[name]=dict(shape=shape,options=p,sha=sha(cad),result=result)
        if name=='forward':
            s.NCE.GetObjectAt(2).GetObjectCell(api.Editors.NCE.ObjectColumn.Par1).DoubleValue=1.27
            modified=run(s,tmp/'edited.zmx',False)
            saved=tmp/'reopened.zmx'
            s.SaveAs(str(saved))
            reopened=run(s,saved)
            assert modified['scale']==reopened['scale']==1.27
            for a in [modified,reopened]:
                assert a['success'] and a['dead']==0 and a['faces']==6
                a['comment']=cad.name
            (root/'native-edit.json').write_text(json.dumps(dict(edited=modified,reopened=reopened),indent=2))
        (root/'native.json').write_text(json.dumps(report,indent=2))
if __name__=='__main__':
    (root/'temp').mkdir(exist_ok=True)
    if '--extract' in sys.argv:
        for name,(shape,p) in trials.items():
            (root/'temp'/(name+'.zmx')).write_text(design(shape+'.step',**p),encoding='utf-16',newline='')
        sys.exit(0)
    from common import api,sha,System
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app is not None and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        with tempfile.TemporaryDirectory(dir=root/'temp') as tmp:probe(app.PrimarySystem,Path(tmp))
    finally:
        if app is not None: app.CloseApplication()

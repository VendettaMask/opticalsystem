from native import *
from pathlib import Path
import shutil,argparse
def collect(app,s,tmp):
    data=dict(sha=sha(source),version=[app.ZOSMajorVersion,app.ZOSMinorVersion],cases={})
    target=tmp/'orig.zmx';target.write_bytes(source.read_bytes())
    runs=('original','edited','reopened')+(('sample',) if mode=='cases' else ())
    for key in runs:
        if key!='edited': assert s.LoadFile(str(tmp/'edit.zmx'if key=='reopened'else target),False)
        z=s.NCE
        if key=='edited':
            z.GetObjectAt(5).GetObjectCell(api.Editors.NCE.ObjectColumn.Par1).DoubleValue=1.4
            z.GetObjectAt(3).GetObjectCell(api.Editors.NCE.ObjectColumn.Par5).DoubleValue=-2.1
            s.SaveAs(str(tmp/'edit.zmx'))
        if key=='sample':
            for i in [1,2]: z.GetObjectAt(i).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue=256
        save=key!='reopened'
        if mode!='cases':key=mode+'-'+key
        p=tmp/(key+'.ZRD')
        t=s.Tools.OpenNSCRayTrace()
        try:
            data.setdefault('toolDefaults',properties(t))
            t.SplitNSCRays=False;t.UsePolarization=mode=='polar';t.ScatterNSCRays=False;t.IgnoreErrors=mode!='cases'
            t.SaveRays=save
            if t.SaveRays:
                t.SaveRaysFile=p.name;t.ZRDFormat=System.Enum.Parse(t.ZRDFormat.GetType(),'UncompressedFullData')
            t.ClearDetectors(0);t.RunAndWaitForCompletion()
            det=z.GetObjectAt(5).ObjectData
            row=data['cases'][key]=dict(progress=t.Progress,success=t.Succeeded,error=t.ErrorMessage,dead=t.DeadRayErrors,source=t.GetTotalRayEnergy(),r=det.XHalfWidth,curve=z.GetObjectAt(3).ObjectData.RotationR,rays=[z.GetObjectAt(i).ObjectData.NumberOfAnalysisRays for i in (1,2)])
        finally:t.Close()
        def result(f):
            try:return f()
            except Exception as ex:return type(ex).__name__+' '+str(ex)[:130]
        row['size']=result(lambda:z.GetDetectorSize(5))
        row['grid']=result(lambda:z.GetDetectorDimensions(5,0,0))
        row['pixel']=[result(lambda:z.GetDetectorData(5,k,j,0.))for k in (0,1,126501)for j in (-1,0,1,2,3,4,5,6,7,8)]
        row['saved']={}
        for ext in ('DDV',):
            path=tmp/(key+'.'+ext)
            row['saved'][ext]=result(lambda:z.SaveDetector(5,str(path)))
            if path.exists():
                (base/(key+'.'+ext+'.gz')).write_bytes(gzip.compress(path.read_bytes(),compresslevel=1,mtime=0))
        if p.exists():
            row['dbSize']=p.stat().st_size
            shutil.move(str(p),str(base/(key+'.ZRD')))
        print(key,row,flush=True)
        record(mode,data)
if __name__=='__main__':
    cli=argparse.ArgumentParser()
    cli.add_argument('--mode',choices=('polar','continued','cases'),default='polar')
    mode=cli.parse_args().mode
    run(collect)

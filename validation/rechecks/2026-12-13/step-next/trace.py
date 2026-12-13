"""Independent ZOS API full, unchanged launch count. The CAD model stays visible and ignored."""
from pathlib import Path
import sys,tempfile,json,gzip,struct
folder=Path(__file__).resolve().parent
sys.path.insert(0,str(folder.parent/'boolean-scatter'))
from common import assets, api, properties, sha
def main():
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app is not None and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        s=app.PrimarySystem
        source=assets/'Miscellaneous/Freeform optimization.zmx'
        report=dict(version=[app.ZOSMajorVersion,app.ZOSMinorVersion],sha256=sha(source),cases={})
        with tempfile.TemporaryDirectory(dir=folder) as temporary:
            tmp=Path(temporary)
            raw=tmp/'original.zmx'
            raw.write_bytes(source.read_bytes())
            assert s.LoadFile(str(raw),False)
            saved=tmp/'edit.zmx'
            for key in ['original','edited','reopened']:
                if key=='edited':
                    s.NCE.GetObjectAt(1).GetObjectCell(api.Editors.NCE.ObjectColumn.Par1).DoubleValue=1.05
                    s.SaveAs(str(saved))
                if key=='reopened': assert s.LoadFile(str(saved),False)
                cad=s.NCE.GetObjectAt(1)
                data=dict(scale=cad.ObjectData.Scale,ignore=str(cad.TypeData.RaysIgnoreObject),
                    visible=not cad.DrawData.DoNotDrawObject,surfaces=cad.CADData.NumberOfSurfaces,
                    launched=s.NCE.GetObjectAt(2).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue)
                assert data['launched']==100000 and data['ignore']=='Always'
                tool=s.Tools.OpenNSCRayTrace()
                try:
                    tool.SplitNSCRays=False; tool.ScatterNSCRays=False; tool.UsePolarization=False
                    tool.IgnoreErrors=False; tool.SaveRays=False; tool.ClearDetectors(0); tool.RunAndWaitForCompletion()
                    data.update(success=tool.Succeeded,message=str(tool.ErrorMessage),dead=tool.DeadRayErrors,source=tool.GetTotalRayEnergy())
                finally:tool.Close()
                grid=list(s.NCE.GetAllDetectorDataSafe(4,0))
                data.update(power=sum(grid),pixels=len(grid),maximum=max(grid))
                assert len(grid)==101*101
                (folder/('native-'+key+'.gz')).write_bytes(gzip.compress(struct.pack('<%dd'%len(grid),*grid),mtime=0))
                report['cases'][key]=data
                print(key,data,flush=True)
                (folder/'trace.json').write_text(json.dumps(report,indent=2,ensure_ascii=False),encoding='utf8')
            assert sha(source)==report['sha256']
    finally:
        if app is not None:app.CloseApplication()
if __name__=='__main__':main()

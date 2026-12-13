"""Million-ray error-location audit. Temporary ZRD files stay on the same drive as this audit."""
from capture import *
from extract import extract
import shutil
def sweep(app,s,tmp):
    assert shutil.disk_usage(tmp).free>25_000_000_000
    data=dict(version=[app.ZOSMajorVersion,app.ZOSMinorVersion],sha=sha(source),cases={})
    text=decode(source.read_bytes())
    for key,distance in [('repeat8','1.00E-08'),('repeat10','1.00E-10')] if '--repeat' in sys.argv else [('dist6','1.00E-06'),('dist8','1.00E-08'),('dist10','1.00E-10')]:
        pp=tmp/(key+'-probe.ZMX')
        if key=='dist6':pp.write_bytes(source.read_bytes())
        else:pp.write_text(text.replace('1.00E-06 5 1.00E-06 1 1 1 1','1.00E-06 5 '+distance+' 1 1 1 1'),encoding='utf-16',newline='')
        assert s.LoadFile(str(pp),False)
        q=data['cases'][key]=dict(distance=float(distance),properties=properties(s.SystemData.NonSequentialData),inputHash=sha(pp))
        assert q['properties']['GlueDistanceInLensUnits']==float(distance)
        record=q['measurement']=capture(s,tmp,key,None,'')
        assert record['success'] and record['count']==1000000
        save('repeat' if '--repeat' in sys.argv else 'sweep',data)
    return data
def main():
    with tempfile.TemporaryDirectory(dir=here)as tmp:
        app=api.ZOSAPI_Connection().CreateNewApplication()
        try:
            assert app is not None and app.IsValidLicenseForAPI
            app.ShowChangesInUI=False
            data=sweep(app,app.PrimarySystem,Path(tmp))
        finally:
            if app is not None:app.CloseApplication()
        print('API closed',flush=True)
        for key,row in data['cases'].items():
            ledger=row['segments']=extract(Path(tmp)/(key+'.ZRD'),key)
            ledger['powerWithinOriginalTolerance']=abs(ledger['errorPower']-row['measurement']['errorPower'])<1e-12
            assert ledger['rayCount']==1000000
            save('repeat' if '--repeat' in sys.argv else 'sweep',data)
if __name__=='__main__':main()

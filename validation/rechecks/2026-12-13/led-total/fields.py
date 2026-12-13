"""Independent full nominal repeat preserving the incident field of each error event."""
from capture import *
from extract import extract
import shutil
def main():
    assert shutil.disk_usage(here).free>8_000_000_000
    with tempfile.TemporaryDirectory(dir=here) as tmp:
        key='fields'
        pp=Path(tmp)/'field.ZMX';pp.write_bytes(source.read_bytes())
        app=api.ZOSAPI_Connection().CreateNewApplication()
        try:
            assert app is not None and app.IsValidLicenseForAPI
            app.ShowChangesInUI=False
            s=app.PrimarySystem;assert s.LoadFile(str(pp),False)
            data=dict(version=[app.ZOSMajorVersion,app.ZOSMinorVersion],file=source.name,sha=sha(source),
                properties=properties(s.SystemData.NonSequentialData))
            data['measurement']=capture(s,Path(tmp),key,None,'')
            save('fields',data)
        finally:app.CloseApplication()
        print('API closed',flush=True)
        data['summary']=extract(Path(tmp)/(key+'.ZRD'),key)
        save('fields',data)
if __name__=='__main__':main()

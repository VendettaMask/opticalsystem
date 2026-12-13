"""Original nominal tracing, detector edit and native round trip.
Keep strict and saved ignore-errors modes separate. Never use aborted strict output as ground truth."""
from native import *
def probe(s,text,tmp,ref):
    folder=assets.parent/'Sources'
    report=dict(version=ref['zosVersion'],cases={})
    for k,name,d,ignore in [('simple','simple LXHL-BD01 LED model.ZMX',2,False),
          ('led-strict','led_model.ZMX',4,False),('led','led_model.ZMX',4,True)]:
        src=folder/name;raw=src.read_bytes();text=decode(raw)
        settings=list(map(float,re.search(r'NSCD [^\r\n]+',text)[0].split()[1:]))
        pp=tmp/(k+'.ZMX');pp.write_bytes(raw)
        report['cases'][k]=entry=dict(file=str(src.relative_to(folder)),sha=sha(src),settings=settings,ignoreErrors=ignore)
        assert s.LoadFile(str(pp),False)
        saved=tmp/(k+'-edit.ZMX')
        for stage in ['original','edited','reopened']:
            if stage=='edited':
                o=s.NCE.GetObjectAt(d)
                o.GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).DoubleValue=11.
                if k=='simple':o.GetObjectCell(api.Editors.NCE.ObjectColumn.Par1).DoubleValue=11.
                s.SaveAs(str(saved))
            if stage=='reopened':
                s.New(False)
                assert s.LoadFile(str(saved),False)
            o=s.NCE.GetObjectAt(d);nx,ny=[o.GetObjectCell(c).IntegerValue for c in (api.Editors.NCE.ObjectColumn.Par3,api.Editors.NCE.ObjectColumn.Par4)]
            waves=s.SystemData.Wavelengths
            n=s.NCE.GetObjectAt(1 if k=='simple' else 3).GetObjectCell(api.Editors.NCE.ObjectColumn.Par2).IntegerValue
            tool=s.Tools.OpenNSCRayTrace()
            try:
                tool.SplitNSCRays=bool(settings[7]);tool.UsePolarization=bool(settings[9]);tool.ScatterNSCRays=bool(settings[8])
                tool.IgnoreErrors=ignore;tool.SaveRays=False
                tool.ClearDetectors(0);tool.RunAndWaitForCompletion()
                q=entry[stage]=dict(success=tool.Succeeded,errors=tool.DeadRayErrors,source=tool.GetTotalRayEnergy(),message=str(tool.ErrorMessage),
                    nx=nx,ny=ny,count=n,waves=[waves.GetWavelength(i).Wavelength for i in range(1,waves.NumberOfWavelengths+1)])
            finally:tool.Close()
            if k=='simple':grid=[float(x)for x in s.NCE.GetAllDetectorDataSafe(d,0)]
            else:
                grid=[];dtype=System.Enum.ToObject(api.Editors.NCE.PolarDetectorDataType,1)
                for pixel in range(1,nx*ny+1):
                    ok,x=s.NCE.GetPolarDetectorData(d,pixel,dtype,0.)
                    assert ok
                    grid.append(x)
            assert len(grid)==nx*ny
            q['power']=sum(grid);dump(f'native-{k}-{stage}',grid)
            print(k,stage,q,flush=True)
            dump('native-led',report)
if __name__=='__main__':run(probe)

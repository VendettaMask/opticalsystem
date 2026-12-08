"""All saved source rays; separate full stochastic comparison from paired controls."""
import hashlib,json,shutil,sys,tempfile,time
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY);app=api.ZOSAPI_Connection().CreateNewApplication();records=[]
original=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Sources/Slide sample.ZMX'
raw=original.read_bytes();text=raw.decode('utf-16' if raw[:2]==b'\xff\xfe' else 'utf8-sig')
settings=next(v.split()[1:] for v in text.splitlines() if v.startswith('NSCD '))
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('Independent native license unavailable')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    with tempfile.TemporaryDirectory(prefix='slide-full-') as scratch:
        copied=Path(scratch)/original.name;shutil.copyfile(original,copied)
        if not s.LoadFile(str(copied),False):raise RuntimeError('Original slide load failed')
        for stage in ('original','edited','reopened'):
            if stage=='edited':
                # Match the Core editor's explicit physical width/height edit:
                # width 12.2 mm, height still 16.2 mm. Source and sigma unchanged.
                number=0;lines=[]
                for line in text.splitlines():
                    tokens=line.split()
                    if tokens[:1]==['NSOH']:number+=1
                    if number==2 and tokens[:2]==['NSOD','1']:tokens[2]='12.2';line='  '+' '.join(tokens)
                    if number==2 and tokens[:2]==['NSOD','2']:tokens[2]=repr(12/12.2);line='  '+' '.join(tokens)
                    lines.append(line)
                changed=Path(scratch)/'edit-input.zmx';changed.write_text('\n'.join(lines)+'\n',encoding='utf-16')
                if not s.LoadFile(str(changed),False):raise RuntimeError('Native edited load failed')
                s.SaveAs(str(Path(scratch)/'edited.zmx'))
            elif stage=='reopened':
                if not s.LoadFile(str(Path(scratch)/'edited.zmx'),False):raise RuntimeError('Native edited reload failed')
            start=time.perf_counter();trace=s.Tools.OpenNSCRayTrace()
            try:
                trace.SplitNSCRays=settings[6]=='1';trace.UsePolarization=settings[7]=='1';trace.ScatterNSCRays=settings[8]=='1'
                trace.IgnoreErrors=False;trace.SaveRays=False;trace.ClearDetectors(0);trace.RunAndWaitForCompletion()
                status=dict(succeeded=trace.Succeeded,sourceEnergy=trace.GetTotalRayEnergy(),deadRayErrors=trace.DeadRayErrors,
                    deadRayThreshold=trace.DeadRayThreshold,message=str(trace.ErrorMessage),split=trace.SplitNSCRays,
                    polarized=trace.UsePolarization,scatter=trace.ScatterNSCRays,referenceEligible=bool(trace.Succeeded and trace.DeadRayErrors==0))
            finally:trace.Close()
            grid=s.NCE.GetAllColorDetectorDataSafe(4,False,1)
            valid,hits=s.NCE.GetColorDetectorData(4,-3,False,1,0,0.,0.)
            if not valid or grid is None:raise RuntimeError('Full native color read failed')
            records.append(dict(stage=stage,originalSha256=hashlib.sha256(raw).hexdigest(),settings=settings,
                seconds=time.perf_counter()-start,trace=status,shape=[grid.GetLength(0),grid.GetLength(1)],
                flux=[float(v) for v in grid],hits=hits,equivalentLaunches=False))
            s.SaveAs(str(out/(stage+'.zmx')))
            (out/'native-slide-full.json').write_text(json.dumps(records,indent=2),encoding='utf8');print('DONE '+stage,flush=True)
finally:
    if app is not None:app.CloseApplication()

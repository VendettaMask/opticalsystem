from pathlib import Path
import sys
repo,out = map(Path,sys.argv[1:3])
code=(repo/'validation/rechecks/2026-12-08/remaining-25-edge/native-raster-columns.py').read_text(encoding='utf8')
code=code.replace("for pattern in ('edge-columns',):","for pattern in ('lattice',):").replace("if pattern=='edge-columns':","if pattern=='lattice':").replace("(255 if x==639 else 0,255 if x==0 else 0,128)","(4*x%256+3,4*y%256+3,255)")
code=code.replace('(.998,1.,1.002)','(.97,.985,.990,.996,.999,1.,1.00001,1.0001,1.0005,1.001,1.002,1.003,1.004,1.005,1.01,1.016,1.01725,1.018,1.02,1.03,1.04,1.05,1.08,1.12)')
code=code.replace("c.Field.SetFieldNumber(1)","c.Wavelength.SetWavelengthNumber(0);c.Field.SetFieldNumber(1)")
code=code.replace('c.Wavelength.SetWavelengthNumber(0);','')
code=code.replace('ISAb'+'errationTypes.Geometric',"ISAb"+"errationTypes.__dict__['None']").replace("api.Analysis.Settings.ExtendedScene.ISAberrationTypes.__dict__['None']","getattr(api.Analysis.Settings.ExtendedScene.ISAberrationTypes,'None')")
code=code.replace("c.Reset()","c.Reset();c.Wavelength.SetWavelengthNumber(1)")
code=code.replace(";c.Wavelength.SetWavelengthNumber(1)","")
out.mkdir(exist_ok=True,parents=True)
(out/'lattice-probe.py').write_text(code,encoding='utf8')
exec(compile(code,str(out/'lattice-probe.py'),'exec'))

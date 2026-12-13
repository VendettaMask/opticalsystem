from pathlib import Path
import sys,hashlib,struct,json,gzip,math,re
out=Path(__file__).resolve().parent
root=out.parents[3]
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
folder=out/'temp'
folder.mkdir(exist_ok=True)
src=root/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Phosphors and Fluorescence/White LED Phosphor.zmx'
raw=src.read_bytes()
def sha(b):return hashlib.sha256(b).hexdigest().upper()
assert sha(raw)=='43C4E2E95DA8BB950BF6E701CAD61AC7AE143D1EE7F04B508D87754939DCE9D0'
txt=raw.decode('utf-16')
assert not re.search(r'(?i)\.dll|NSOG',txt)
assert re.findall('NSOH (\\S+)',txt)==['NSC_SFIL','NSC_IMPT','NSC_CBLK','NSC_SLEN','NSC_DETC']
result=dict(source=sha(raw),cases={})
resultPath=out/'native.json'
def save():
 resultPath.write_text(json.dumps(result,indent=2)+'\n',encoding='utf8')
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
def inspect(obj):
 ret={}
 for k in dir(obj):
  if k.startswith('_') or k.startswith('get_')or k.startswith('set_'):continue
  try:
   val=getattr(obj,k)
   if not callable(val):ret[k]=str(val)
  except:pass
 return ret
def trace(s,key,rows):
 path=folder/key
 path.mkdir(exist_ok=True)
 f=path/src.name
 f.write_bytes(raw if rows==txt else rows.encode('utf-16'))
 assert s.LoadFile(str(f),False)
 n=s.NCE
 assert n.NumberOfObjects==5
 obj=n.GetObjectAt(1)
 count=obj.GetObjectCell(api.Editors.NCE.ObjectColumn.Par2)
 assert count.IntegerValue==100000
 bulk=n.GetObjectAt(3)
 data=bulk.VolumePhysicsData
 if key=='original':
  result['shapes']=[dict(index=i,type=str(n.GetObjectAt(i).Type),material=str(n.GetObjectAt(i).Material))for i in range(1,6)]
  result['bulk']=inspect(data)
  result['keys']=dir(data)
  result['detector']=inspect(n.GetObjectAt(5))
  result['waves']=[s.SystemData.Wavelengths.GetWavelength(i).Wavelength for i in range(1,s.SystemData.Wavelengths.NumberOfWavelengths+1)]
  save()
 small=key not in ['original','edited','reopened']
 if small:count.IntegerValue=4096
 rays=count.IntegerValue
 tool=s.Tools.OpenNSCRayTrace()
 try:
  tool.SplitNSCRays=True;tool.UsePolarization=True;tool.ScatterNSCRays=key!='off';tool.IgnoreErrors=False
  tool.SaveRays=small
  if small:
   tool.SaveRaysFile='sample.zrd'
   tool.ZRDFormat=System.Enum.Parse(tool.ZRDFormat.GetType(),'UncompressedFullData')
  tool.ClearDetectors(0);tool.RunAndWaitForCompletion()
  row=dict(sha=sha(f.read_bytes()),rays=rays,succeeded=tool.Succeeded,errors=tool.DeadRayErrors,source=tool.GetTotalRayEnergy(),
           scatter=tool.ScatterNSCRays,split=tool.SplitNSCRays,polarized=tool.UsePolarization,ignoreErrors=tool.IgnoreErrors,message=str(tool.ErrorMessage))
 finally:tool.Close()
 row['detectors']={}
 for i in (5,):
  grid=[]
  for px in range(1,10001):
   ok,p=n.GetColorDetectorData(i,px,False,1,0,0,0.)
   assert ok
   grid.append(float(p))
  row['detectors'][i]=dict(total=math.fsum(grid))
  (out/(key+f'-d{i}.bin.gz')).write_bytes(gzip.compress(struct.pack('<10000d',*grid),mtime=0))
 if small:
  db=(path/'sample.zrd').read_bytes()
  row['zrd']=sha(db)
  (out/(key+'.zrd.gz')).write_bytes(gzip.compress(db,compresslevel=3,mtime=0))
 result['cases'][key]=row
 print(key,row,flush=True);save()
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
 assert app and app.IsValidLicenseForAPI
 app.ShowChangesInUI=False
 result['version']=[app.ZOSMajorVersion,app.ZOSMinorVersion]
 s=app.PrimarySystem
 trace(s,'original',txt)
 trace(s,'zrd',txt)
 trace(s,'off',txt)
finally:
 if app: app.CloseApplication()
 result['closed']=True;save()
assert src.read_bytes()==raw

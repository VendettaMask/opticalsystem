"""Only the packaged native shapes and archived BeamSplit coating table, in an isolated standalone session."""
from pathlib import Path
import sys,hashlib,struct,json,gzip,math,re
out=Path(__file__).resolve().parent
root=out.parents[3]
sys.path.insert(0,str(root/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
folder=out/'temp'
folder.mkdir(exist_ok=True)
src=root/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Phosphors and Fluorescence/Fluorescence Example using Waveshift.ZMX'
docs=Path.home()/'Documents/Zemax'
factory=Path(r'D:\Program Files\ANSYS Inc\v261\Zemax OpticStudio\ZemaxData')
raw=src.read_bytes()
def sha(b):return hashlib.sha256(b).hexdigest().upper()
assert sha(raw)=='E299731DD2247D9F260F8266F7F5F0A9F129CB008170E85E9BC7BC2A674D6E1D'
txt=raw.decode('utf-16')
assert not re.search(r'(?i)\.dll|NSOG',txt)
assert re.findall('NSOH (\\S+)',txt)==['NSC_SRCE','NSC_RBLK','NSC_RBLK','NSC_DETC','NSC_DETC']
def coating(path):
 b=(path/'Coatings/COATING.DAT').read_bytes()
 data=b.decode('utf-16') if b[:2]==b'\xff\xfe' else b.decode('latin1')
 sections=[data[i.start():].splitlines()[:4] for i in re.finditer(r'(?im)^TABLE BEAMSPLIT\b',data)]
 assert sections and all(a==sections[0]for a in sections)
 return dict(sha=sha(b),count=len(sections),table=sections[0])
result=dict(source=sha(raw),catalog=coating(docs),vendor=coating(factory),cases={})
assert result['catalog']['table']==result['vendor']['table']
resultPath=out/'native.json'
def save():
 resultPath.write_text(json.dumps(result,indent=2)+'\n',encoding='utf8')
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
def trace(s,key,rows,edit=False):
 path=folder/key
 path.mkdir(exist_ok=True)
 f=path/src.name
 f.write_bytes(raw if rows==txt else rows.encode('utf-16'))
 assert s.LoadFile(str(f),False)
 n=s.NCE
 assert n.NumberOfObjects==5
 obj=n.GetObjectAt(1)
 count=obj.GetObjectCell(api.Editors.NCE.ObjectColumn.Par2)
 if key in ['original','edited','reopened']:assert count.IntegerValue==1000000
 if key=='original':
  result['shapes']=[dict(index=i,type=str(n.GetObjectAt(i).Type),material=str(n.GetObjectAt(i).Material))for i in range(1,6)]
  bulk=n.GetObjectAt(2)
  result['bulkKeys']=[k for k in dir(bulk) if 'ulk' in k or 'catter' in k]
  result['waves']=[s.SystemData.Wavelengths.GetWavelength(i).Wavelength for i in range(1,s.SystemData.Wavelengths.NumberOfWavelengths+1)]
  result['objKeys']=[k for k in dir(bulk) if 'oat' in k or 'ropert' in k]
 small=key not in ['original','edited','reopened']
 if small:count.IntegerValue=16384 if key in ['zrd','fraction','reverse'] else 512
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
 for i in (4,5):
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
 if edit:
  e=path/'edited_copy.zmx'
  s.SaveAs(str(e))
  return e.read_bytes().decode('utf-16')

app=api.ZOSAPI_Connection().CreateNewApplication()
try:
 assert app and app.IsValidLicenseForAPI
 app.ShowChangesInUI=False
 result['version']=[app.ZOSMajorVersion,app.ZOSMinorVersion]
 s=app.PrimarySystem
 trace(s,'original',txt)
 edit=txt.replace('NSOB 0 1 0 5.000000000000E-01','NSOB 0 1 0 7.500000000000E-01')
 assert edit!=txt
 saved=trace(s,'edited',edit,True)
 trace(s,'reopened',saved)
 trace(s,'zrd',txt)
 trace(s,'off',txt)
 trace(s,'noshift',txt.replace('NSOB 201 2 1.00000000E+00',''))
 trace(s,'fraction',txt.replace('NSOB 201 2 1.00000000E+00','NSOB 201 2 4.00000000E-01'))
 trace(s,'second',txt.replace('NSOB 201 2 1.00000000E+00','NSOB 202 2 1.00000000E+00'))
 trace(s,'short',txt.replace('NSOB 0 1 0 5.000000000000E-01','NSOB 0 1 0 1.000000000000E-01'))
 trace(s,'repeat',txt.replace('NSOB 0 1 0 5.000000000000E-01','NSOB 0 1 1 1.000000000000E-01'))
 trace(s,'reverse',txt.replace('NSOB 201 2 1.00000000E+00','NSOB 201 2 1.00000000E+00\r\n  NSOB 202 1 1.00000000E+00'))
finally:
 if app: app.CloseApplication()
 result['closed']=True;save()
assert src.read_bytes()==raw

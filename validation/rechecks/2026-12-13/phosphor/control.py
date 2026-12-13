from pathlib import Path
src=(Path(__file__).resolve().parent/'native.py').read_text()
exec(src.replace("resultPath=out/'native.json'","resultPath=out/'control.json'").replace("result['bulk']=inspect(data)","""result['bulk']=inspect(data.ModelSettings)
  result['spectrum']=inspect(n.GetObjectAt(5).TypeData)
  result['scatter']=inspect(bulk.CoatScatterData)
  result['face']=inspect(bulk.CoatScatterData.GetFaceData(1))
  result['sourceSettings']=inspect(obj.SourcesData)
  result['system']=inspect(s.SystemData.NonSequentialData)""").replace("tool.IgnoreErrors=False","tool.IgnoreErrors=True").replace("  tool.SaveRays=small","  tool.SaveRays=True").replace("  if small:\n   tool.Save","  if True:\n   tool.Save").replace(" if small:\n  db"," if True:\n  db").replace("  tool.ClearDetectors","  row0=inspect(tool);tool.ClearDetectors").replace("message=str(tool.ErrorMessage))","message=str(tool.ErrorMessage),detail=inspect(tool))").replace("key+f'-d{i}","'ctrl-'+key+f'-d{i}").replace("key+'.zrd.gz'","'ctrl-'+key+'.zrd.gz'").replace(" trace(s,'zrd',txt)\n trace(s,'off',txt)",""))

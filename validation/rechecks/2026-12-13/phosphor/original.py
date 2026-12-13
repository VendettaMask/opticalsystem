from pathlib import Path
src=(Path(__file__).resolve().parent/'native.py').read_text()
settings=['original','edited','reopened']
src=src.replace("resultPath=out/'native.json'","resultPath=out/'original.json'").replace('path=folder/key',"path=folder/('saved-'+key)").replace("tool.SplitNSCRays=True;tool.UsePolarization=True","tool.SplitNSCRays=False;tool.UsePolarization=False").replace("key+f'-d{i}","'saved-'+key+f'-d{i}").replace("key+'.zrd.gz'","'saved-'+key+'.zrd.gz'").replace(" if key=='original':",""" if key=='edited':
  saved=path/'edited-copy.zmx'
  s.SaveAs(str(saved))
  result['editedRows']=str(saved)
 if key in ('edited','reopened'):
  assert data.ModelSettings.PLDensity==1.55e17
 if key=='original':""").replace(" trace(s,'zrd',txt)\n trace(s,'off',txt)",""" edit=txt.replace('3.100000000000E+17','1.550000000000E+17')
 assert edit!=txt
 trace(s,'edited',edit)
 trace(s,'reopened',Path(result['editedRows']).read_bytes().decode('utf-16'))
 trace(s,'zrd',txt)""")
exec(src)

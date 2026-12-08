"""Read native pickup values and column identities without tracing or editing originals."""
import json
from pathlib import Path
import shutil
import sys
import tempfile
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
app=api.ZOSAPI_Connection().CreateNewApplication()
if app is None:raise RuntimeError('Independent native server unavailable')
try:
    app.ShowChangesInUI=False
    with tempfile.TemporaryDirectory(prefix='nsc-pickup-') as scratch:
        original=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Colorimetry/Example 2 Black Body and Grating.ZMX'
        copied=Path(scratch)/original.name;shutil.copyfile(original,copied)
        system=app.PrimarySystem
        if not system.LoadFile(str(copied),False):raise RuntimeError('Cannot read native pickup fixture')
        obj=system.NCE.GetObjectAt(2)
        columns={};values={}
        for index in range(1,13):
            column=getattr(api.Editors.NCE.ObjectColumn,'Par'+str(index));cell=obj.GetObjectCell(column)
            columns[str(column)]=int(column)
            values[str(column)]={'header':str(cell.Header),'value':cell.DoubleValue if str(cell.DataType)=='Double' else cell.IntegerValue}
        solve=obj.GetObjectCell(api.Editors.NCE.ObjectColumn.Par9).GetSolveData()
        candidates={name:str(getattr(solve,name)) for name in dir(solve) if name.startswith('_S_')}
        result={'columns':columns,'values':values,'solveType':str(solve.Type),'solveAccessors':candidates}
        for name in candidates:
            try:
                typed=getattr(solve,name)
                if typed is not None:
                    result[name]={key:str(getattr(typed,key)) for key in dir(typed) if not key.startswith('_') and key in ('Object','ObjectNumber','Column','PickupColumn','ScaleFactor','Offset','Scale','Parameter')}
            except Exception:pass
        (out/'native-pickup-values.json').write_text(json.dumps(result,indent=2),encoding='utf8');print(json.dumps(result,indent=2))
finally:app.CloseApplication()

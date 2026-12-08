import json,sys
from pathlib import Path
repo=Path(sys.argv[1]);out=Path(sys.argv[2]);out.mkdir(parents=True,exist_ok=True)
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
from System.Reflection import Assembly
assembly=Assembly.LoadFrom(str(DEFAULT_ZEMAX_DIRECTORY/'ZOSAPI_Interfaces.dll'))
app=api.ZOSAPI_Connection().CreateNewApplication()
try:
    if app is None or not app.IsValidLicenseForAPI:raise RuntimeError('No independent native API')
    app.ShowChangesInUI=False;s=app.PrimarySystem
    s.LoadFile(str(repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples/Miscellaneous/Digital_projector_flys_eye_homogenizer.zmx'),False)
    result={};interface=assembly.GetType('ZOSAPI.Editors.NCE.INCERow')
    for number in [3,5]:
        obj=s.NCE.GetObjectAt(number);groups={}
        for name in ['CADData','DrawData','TypeData','ObjectData']:
            group=interface.GetProperty(name);instance=group.GetValue(obj);values={}
            for prop in group.PropertyType.GetProperties():
                if prop.GetIndexParameters().Length:continue
                t=prop.PropertyType
                if t.IsPrimitive or t.IsEnum or t.FullName=='System.String':
                    try:values[prop.Name]=str(prop.GetValue(instance))
                    except Exception as e:values[prop.Name]=str(e).splitlines()[0]
            groups[name]=values
        result[number]=groups
    (out/'native-lenslet-properties.json').write_text(json.dumps(result,indent=2),encoding='utf8')
    print(json.dumps(result,indent=2),flush=True)
finally:
    if app is not None:app.CloseApplication()

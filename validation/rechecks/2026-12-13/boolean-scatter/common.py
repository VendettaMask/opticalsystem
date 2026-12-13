"""Read original and controlled copies with a separate invisible ZOS-API application."""
from pathlib import Path
import sys,tempfile,hashlib,json,re,difflib
out=Path(__file__).resolve().parent
repo=out.parents[3]
assets=repo/'src/OpticalSystemDesign.App/Assets/NonSequentialExamples'
source=next((assets/'Geometry Creation').glob('Boolean Example 3*'))
sys.path.insert(0,str(repo/'tools/zemax_parity'))
from zosapi_export import load_zosapi,DEFAULT_ZEMAX_DIRECTORY
api=load_zosapi(DEFAULT_ZEMAX_DIRECTORY)
import System
def sha(path):return hashlib.sha256(path.read_bytes()).hexdigest()
def save(name,data):(out/name).write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding='utf-8')
def properties(obj):
    data={}
    for key in sorted(dir(obj)):
        if key.startswith('_') or not key[0].isupper():continue
        try:
            item=getattr(obj,key)
            if callable(item):continue
            if isinstance(item,(str,int,bool,float)) or item is None:data[key]=item
            elif item.GetType().IsEnum:data[key]=str(item)
            else:data[key]=str(item.GetType())
        except Exception as error:data[key]={'exception':type(error).__name__}
    return data
def decode(data):return data.decode('utf-16') if data[:2]==b'\xff\xfe' else data.decode('utf-8-sig')
def edit(text,parent=None,child=None):
    for idx,edits in [(1,parent),(0,child)]:
        if edits is None:continue
        def replace(match):
            fields=match[0].split()
            for k,v in edits.items():fields[k+1]=str(v)
            return ' '.join(fields)
        text,n=re.subn(f'NSCS 2 {idx} 1 [^\r\n]+',replace,text)
        assert n==1
    return text
def run(probe):
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app is not None and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        uda='Objects/Apertures/letterC.uda'
        assert sha(Path(app.ZemaxDataDir)/uda)==sha(assets/uda)
        report=dict(zosVersion=[app.ZOSMajorVersion,app.ZOSMinorVersion],file=source.name,sourceSha256=sha(source),udaSha256=sha(assets/uda),cases={})
        s=app.PrimarySystem
        with tempfile.TemporaryDirectory() as tmp:probe(s,decode(source.read_bytes()),Path(tmp),report)
        assert report['sourceSha256']==sha(source)
    finally:
        if app is not None:app.CloseApplication()

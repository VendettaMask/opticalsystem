"""Read isolated copies of both samples and toggle only the CAD ignore bit as a control."""
from pathlib import Path
import sys,tempfile,re,json
folder = Path(__file__).resolve().parent
sys.path.insert(0,str(folder.parent/'boolean-scatter'))
from common import assets, api, properties, decode, sha

def inspect(system, path):
    assert system.LoadFile(str(path),False)
    def fields(obj):
        return {k:v for k,v in properties(obj).items()
                if not re.fullmatch('Par[0-9]+',k) and not k.endswith("Cell") and not str(v).startswith("ZemaxUI.")}
    z=system.NCE
    objects=[z.GetObjectAt(i) for i in range(1,z.NumberOfObjects+1)]
    cad,=[o for o in objects if 'CAD' in str(o.Type).upper()]
    return dict(types=[str(o.Type) for o in objects],row=fields(cad),data=fields(cad.ObjectData),
                cad=fields(cad.CADData),draw=fields(cad.DrawData),typesettings=fields(cad.TypeData),
                coat=fields(cad.CoatScatterData),
                parameters={str(i):[str(c.Header),str(c.Value)] for i in range(1,10)
                            if (c:=cad.GetObjectCell(getattr(api.Editors.NCE.ObjectColumn,'Par'+str(i))))},
                ncetools=[str(m) for m in z.GetType().GetMethods() if any(k in m.Name for k in ('CAD','Bound','Box','Geometry','Extent'))],
                cadtools=[str(m) for m in cad.CADData.GetType().GetMethods() if not re.match('^(get|set)_',m.Name)])

def main():
    app=api.ZOSAPI_Connection().CreateNewApplication()
    try:
        assert app is not None and app.IsValidLicenseForAPI
        app.ShowChangesInUI=False
        root=Path(app.ZemaxDataDir)
        report={"version":[app.ZOSMajorVersion,app.ZOSMinorVersion],"cases":{}}
        with tempfile.TemporaryDirectory(dir=folder) as temporary:
            temp=Path(temporary)
            for source in [assets/'Miscellaneous/Freeform optimization.zmx',assets/'Phosphors and Fluorescence/White LED Phosphor.zmx']:
                text=decode(source.read_bytes())
                match,=re.findall(r'NSOH NSC_IMPT \d+ \d+ ([^\r\n]+)',text)
                step=root/'Objects/CAD Files'/match.strip()
                n=Path(str(step)+'.ZMN')
                local=root/'Samples/Non-sequential'/source.relative_to(assets)
                inputs=[source,local,step,n]
                frozen=[sha(p) for p in inputs]
                raw=temp/'original.zmx'
                raw.write_bytes(source.read_bytes())
                first=inspect(app.PrimarySystem,raw)
                edited,count=re.subn(r'(NSOH NSC_IMPT [^\r\n]+\r?\n(?:[^\r\n]*\r?\n){2} *NSCS 4 \d+ )1 ',r'\g<1>0 ',text)
                assert count==1
                toggle=temp/'control.zmx'
                toggle.write_text(edited,encoding='utf-16',newline='')
                second=inspect(app.PrimarySystem,toggle)
                assert [sha(p) for p in inputs]==frozen
                report['cases'][source.name]=dict(hashes=dict(zip([source.name,'native-design',step.name,n.name],frozen)),
                    original=first,control=second,controlSha256=sha(toggle))
                (folder/'native.json').write_text(json.dumps(report,indent=2,ensure_ascii=False),encoding='utf8')
                print(source.name,first['typesettings'],first['draw'],first['data'],flush=True)
    finally:
        if app is not None:app.CloseApplication()
if __name__=='__main__':main()

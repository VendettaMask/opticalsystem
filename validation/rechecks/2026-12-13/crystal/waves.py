"""Read the complete active native wavelength tables of all pure NSC originals."""
from native import *
def probe(s,text,tmp,ref):
    root=assets.parent
    report=dict(version=ref['zosVersion'],cases={})
    for index,src in enumerate(sorted(root.rglob("*.zmx"))):
        raw=src.read_bytes()
        try: text=decode(raw)
        except UnicodeDecodeError:text=raw.decode("latin-1")
        if not re.search(r"(?m)^MODE NSC\b",text):continue
        ft=re.search(r"(?m)^FTYP [^\r\n]+",text)
        rows=re.findall(r"(?m)^WAVM (\d+) (\S+) (\S+)",text)
        key=src.relative_to(root).as_posix()
        pp=tmp/(f'case{index}.zmx')
        pp.write_bytes(raw)
        item=report["cases"][key]=dict(sha=sha(src),declared=int(ft[0].split()[4]) if ft else None,records=len(rows))
        try:
            assert s.LoadFile(str(pp),False)
            w=s.SystemData.Wavelengths
            n=w.NumberOfWavelengths;item["active"]=n
            item["slots"]=[(float(x),float(y)) for _,x,y in rows]
            item["native"]=[(w.GetWavelength(j).Wavelength,w.GetWavelength(j).Weight) for j in range(1,n+1)]
            item["match"]=item["declared"]==n and all(abs(x-a)<1e-10 and abs(y-b)<1e-8
                for (x,y),(a,b) in zip(item['native'],item['slots']))
        except Exception as e:item["error"]=str(e)
        dump('waves',report)
        print(index,key.encode('ascii','replace'),item.get("active"),item["declared"],item.get("match"),flush=True)
if __name__=='__main__':run(probe)

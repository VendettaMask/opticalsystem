"""One factor controls on temporary files only: reduce one distance field; no edits to the nominal reference."""
from capture import *
def sweep(app,s,tmp):
    data=dict(version=[app.ZOSMajorVersion,app.ZOSMinorVersion],sha=sha(source),cases={})
    pp=tmp/'probe.ZMX';text=decode(source.read_bytes())
    for key,distance in [('nominal','1.00E-06'),('tight8','1.00E-08'),('tight10','1.00E-10'),('tight12','1.00E-12')]:
        if key=='nominal':pp.write_bytes(source.read_bytes())
        else:pp.write_text(text.replace('1.00E-06 5 1.00E-06 1 1 1 1','1.00E-06 5 '+distance+' 1 1 1 1'),encoding='utf-16',newline='')
        assert s.LoadFile(str(pp),False)
        sysdata=s.SystemData
        objects={n:properties(getattr(sysdata,n))for n in dir(sysdata) if 'sequential' in n.lower() and not n.startswith('_') and not callable(getattr(sysdata,n))}
        if not objects:objects={'members':list(dir(sysdata))}
        if key=='nominal':print(objects,flush=True)
        q=data['cases'][key]=dict(distance=float(distance),properties=objects)
        saved=tmp/f'{key}.ZMX';s.SaveAs(str(saved));q['resaved']=next(line for line in decode(saved.read_bytes()).splitlines()if line.startswith('NSCD '))
        save('distance',data)
        if key!='nominal':
            q['measurement']=capture(s,tmp,key)
            save('distance',data)
    assert data['sha']==sha(source)
if __name__=='__main__':run(sweep)

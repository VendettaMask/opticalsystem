from native import *
def capture(s,text,tmp,report):
    for name,edits in [('count1',{5:1}),('count5',{5:5}),('all',{3:1}),('none',{3:0}),('half',{3:.5,5:7})]:
        current=tmp/(name+'.ZMX')
        current.write_bytes(edit(text,edits).encode('utf-16'))
        assert s.LoadFile(str(current),False)
        entry=report['cases'][name]=dict(inputSha=sha(current),edits=edits)
        saved=tmp/(name+'-resaved.ZMX')
        s.SaveAs(str(saved))
        entry['resaved']=[l.strip() for l in decode(saved.read_bytes()).splitlines() if re.match(r'\s*NSCS 2 \d+ 1 ',l)]
        entry['control']=trace(s,tmp,name,64)
        save('controls.json',report)
if __name__=='__main__': run(capture)

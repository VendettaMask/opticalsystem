from common import *
def probe(s,text,tmp,report):
    assert s.LoadFile(str(source),False)
    for i in [2,4]:
        block=s.NCE.GetObjectAt(i).CoatScatterData
        print("coat",i,properties(block),[k for k in dir(block) if k[0].isupper()])
        for m in block.GetType().GetMethods():
            if 'Face' in m.Name:print(m.ToString())
        for m in ['GetFaceData','GetFace','GetFaceSettings']:
            if hasattr(block,m):
                face=getattr(block,m)(1 if i==2 else 0)
                print("face",i,properties(face),[k for k in dir(face) if k[0].isupper()])
run(probe)

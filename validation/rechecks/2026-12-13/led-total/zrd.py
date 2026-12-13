"""Read the captured 2005 uncompressed ZRDs. First two records are checked against the API reader."""
from pathlib import Path
import struct,numpy as np,json,collections,gzip,sys
base=Path(__file__).resolve().parent
fieldNames='status segmentLevel hitObj hitFace unused insideOf segmentParent storage xybin lmbin index startingPhase x y z l m n xNorm yNorm zNorm pathLength intensity phaseOf phaseAt exr exi eyr eyi ezr ezi extra1 extra2 extra3 extra4'.split()
fmt=np.dtype(dict(names=fieldNames,formats=['<i4']*10+['<f8']*25))
def read(key):
    raw=(base/(key+'.zrd')).read_bytes()
    version,n=struct.unpack_from('<ii',raw)
    assert version==2005
    pos=8
    preview=json.loads((base/(key+'-preview.json')).read_bytes())
    ir=0
    while pos<len(raw):
        size=struct.unpack_from('<i',raw,pos)[0]
        assert 0<size<=n
        pos+=4
        seg=np.frombuffer(raw,fmt,count=size,offset=pos)
        if ir<len(preview):
            ref=preview[ir]
            assert len(seg)==ref['ray']['numSegments']==len(ref['segments'])
            for row,expected in zip(seg,ref['segments']):
                for k,v in expected.items():
                    if k not in fieldNames or k=='status':continue
                    if row['segmentLevel']==0 and k.endswith('Norm'):continue
                    assert row[k]==v,(k,row[k],v)
        ir+=1
        pos+=size*fmt.itemsize
        yield seg
def summary(key):
    files=list(read(key))
    data=np.concatenate(files)
    source=data[data['segmentLevel']==0]
    lens=np.array([len(a) for a in files])
    print(key,len(files),len(data),len(source),lens.max(),data['segmentLevel'].max(),sorted(set(data['status'])),flush=True)
    print('x/y/z/l/m/n/wl',[(x,source[x].min(),source[x].max(),source[x].mean(),source[x].std())for x in ['x','y','z','l','m','n','xNorm']])
    for status in sorted(set(data['status'])):
        s=data[data['status']==status]; print(status,len(s),int(s['segmentLevel'].max()),s['intensity'].sum(),dict(collections.Counter(s['hitObj'].tolist())))
    return files,data
if __name__=='__main__':
    for name in sys.argv[1:]or['sample']:summary(name)

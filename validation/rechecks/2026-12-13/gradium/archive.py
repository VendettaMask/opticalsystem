"""Verify uncompressed ZRD fields against the ZOSAPI full-data samples.
Compact references retain all launches plus the two interfaces and detector.
"""
import json,struct,mmap,gzip
from pathlib import Path
here=Path(__file__).resolve().parent
reference=json.loads((here/'native.json').read_text(encoding='utf8'))
assert reference['closed']
layout=struct.Struct('<10i25d')
for state in reference['sets']:
    name=state['name']
    src=here/'native'/name/'gradium.zrd'
    count=0
    maximum=0
    minimum=float('inf')
    with src.open('rb') as f, gzip.GzipFile(filename=str(here/(name+'-boundaries.bin.gz')),mode='wb',mtime=0,compresslevel=1) as out:
        b=mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ)
        assert struct.unpack_from('<ii',b)==(2005,500)
        i=8
        while i<len(b):
            num=struct.unpack_from('<i',b,i)[0];i+=4
            if count<len(state['rays']):
                rows=state['rays'][count]['hits']
                assert num==len(rows)
                for j,q in enumerate(rows):
                    a=layout.unpack_from(b,i+j*240)
                    for key,k in zip('hitObj hitFace index x y z l m n pathLength intensity'.split(),(2,3,10,12,13,14,15,16,17,21,22),strict=True):
                        assert a[k]==q[key],(key,a[k],q[key])
            launch,entrance,exit,detector=[layout.unpack_from(b,i+j*240) for j in (0,1,num-2,num-1)]
            assert [p[2] for p in (launch,entrance,exit,detector)]==[1,2,2,3]
            assert entrance[3]==1 and exit[3]==2 and detector[3]==0
            prior=layout.unpack_from(b,i+(num-4)*240)
            maximum=max(maximum,exit[21]);minimum=min(minimum,(exit[14]-prior[14])/prior[17])
            out.write(struct.pack('<i16d',num,*launch[12:14],*entrance[12:15],*exit[12:15],*detector[12:18],detector[22],exit[21]))
            i+=num*240;count+=1
        assert count==100000 and i==len(b)
        print(name,count,'max terminal length',maximum,'min previous tangent distance',minimum)

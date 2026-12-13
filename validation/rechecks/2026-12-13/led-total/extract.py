"""Stream packed 2005 ZRD records, retain only error segments and source statistics."""
from pathlib import Path
import mmap,struct,gzip,json,collections,time,sys
here=Path(__file__).resolve().parent
unpack=struct.Struct('<10i25d').unpack_from
i32=struct.Struct('<i').unpack_from
def extract(path,key):
    with path.open('rb')as f,mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ) as raw:
        version,maxSeg=struct.unpack_from('<ii',raw)
        assert version==2005
        start=time.perf_counter();pos=8;nr=0;count=0;errors=[]
        # bit 8 of status (RayError) is byte 1 in the little-endian packed record.
        while pos<len(raw):
            n=i32(raw,pos)[0];pos+=4
            assert 0<n<=maxSeg
            nr+=1
            high=raw[pos+1:pos+240*n:240]
            if any(high):
                for i,v in enumerate(high):
                    if v&1:
                        row=unpack(raw,pos+i*240);parent=unpack(raw,pos+row[6]*240)
                        errors.append(dict(ray=nr,segment=i,status=row[0],level=row[1],object=row[2],face=row[3],inside=row[5],parent=row[6],
                            previousObject=parent[2],previousFace=parent[3],wavelength=unpack(raw,pos)[18],origin=parent[12:15],
                            endpoint=row[12:15],direction=row[15:18],normal=row[18:21],length=row[21],power=row[22],index=row[10],field=row[25:31]))
            count+=n;pos+=n*240
        assert pos==len(raw)
    data=dict(rayCount=nr,segments=count,seconds=time.perf_counter()-start,errorCount=len(errors),errorPower=sum(row['power']for row in errors))
    print(key,data,flush=True)
    data['errors']=errors
    (here/(key+'-errors.json.gz')).write_bytes(gzip.compress(json.dumps(data).encode('utf8'),compresslevel=3,mtime=0))
    return {k:v for k,v in data.items() if k!='errors'}
if __name__=='__main__':
    for key in sys.argv[1:]:extract(here/(key+'.zrd'),key)

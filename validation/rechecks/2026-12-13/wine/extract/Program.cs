using System.IO.MemoryMappedFiles;
using System.Text.Json;
using System.Security.Cryptography;
foreach(var state in args){
var filename=state+".zrd";
var length=new FileInfo(filename).Length;
using var file=MemoryMappedFile.CreateFromFile(filename,FileMode.Open,null,0,MemoryMappedFileAccess.Read);
using var view=file.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read);
using var sample=new BinaryWriter(File.Create(state+"-check.zrd"));
using var src=new BinaryWriter(File.Create(state+"-source.bin"));
int count=0, hits=0,errors=0;
var statuses=new Dictionary<int,int>();
var powers=new double[501*501];
var cells=new int[30*30];
double power=0;
unsafe{
byte* ptr=null;
view.SafeMemoryMappedViewHandle.AcquirePointer(ref ptr);
try{
    if(*(int*)ptr!=2005)throw new Exception();
    sample.Write(new ReadOnlySpan<byte>(ptr,8));
    var p=ptr+8;
    while(p<ptr+length){
        int n=*(int*)p;
        if(n<1||n>500||p+4+240*n>ptr+length)throw new Exception();
        var first=p+4;
        if(*(int*)(first+8)!=4)throw new Exception();
        double x=*(double*)(first+56),y=*(double*)(first+64)+5;
        int ix=(int)Math.Round(x*2/Math.Sqrt(3)),iy=(int)Math.Round(y+(ix&1)*.5);
        cells[(ix+15)*30+iy+15]++;
        if(*(double*)(first+96)!=1)throw new Exception("not collimated");
        byte wave=*(double*)(first+104)<.5?(byte)1:(byte)2;
        var end=first+240*(n-1);
        int obj=*(int*)(end+8);
        int last=*(int*)end;
        statuses[last]=statuses.GetValueOrDefault(last)+1;
        if(obj==5){
           hits++;double amount=*(double*)(end+136);
           power+=amount;
           int bin=*(int*)(end+32);
           powers[bin]+=amount;
        }
        else if(last!=1)errors++;
        src.Write(x);src.Write(y-5);src.Write(wave);src.Write((short)n);src.Write((byte)obj);
        if(count%271==0)sample.Write(new ReadOnlySpan<byte>(p,4+240*n));
        count++;
        p+=4+240*n;
    }
}finally{view.SafeMemoryMappedViewHandle.ReleasePointer();}
}
using(var h=File.Create(state+"-flux.bin"))h.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(powers.AsSpan()));
var stats=new{state,length,count,hits,errors,power,statuses,cells};
File.WriteAllText(state+"-stats.json",JsonSerializer.Serialize(stats));
Console.WriteLine(JsonSerializer.Serialize(new{state,length,count,hits,errors,power,statuses}));
}
using System.IO.Compression;
foreach (var tag in args)
{
 var sx = tag.EndsWith("edited") ? 1.4 : 1.2;
 const int pixels=101*101*25;
 var ar=new int[3,pixels];
 using var f=new BufferedStream(File.OpenRead(tag+".ZRD"),1<<20); using var reader=new BinaryReader(f);
 if(reader.ReadInt32()!=2005)throw new Exception("format");reader.ReadInt32();
 var r=new byte[240];
 while(f.Position<f.Length){
   int n=reader.ReadInt32();double ax=0,ay=0,az=0;
   for(int j=0;j<n;j++){
     f.ReadExactly(r);var inside=BitConverter.ToInt32(r,20);
     var bx=BitConverter.ToDouble(r,56);var by=BitConverter.ToDouble(r,64);var bz=BitConverter.ToDouble(r,72);
     if(j>0&&inside is 5 or 6) {
       var x=new Axis(ax,bx,sx,101);var y=new Axis(ay,by,1.2,101);var z=new Axis(az,bz,10,25);
       double length=BitConverter.ToDouble(r,128);
       double t=0;bool previousThin=false;
       while(x.Valid&&y.Valid&&z.Valid) {
         int offset=x.Index+101*(y.Index+101*z.Index);
         var u=Math.Min(x.Next,Math.Min(y.Next,z.Next));
         bool record=t>0||x.Edge||y.Edge||z.Edge;
         if(record)ar[0,offset]++;
         double d=(Math.Min(1,u)-t)*length;
         if(previousThin)ar[2,offset]++;
         previousThin=d>0&&d<1e-6;
         if(previousThin&&record)ar[1,offset]++;
         if(!(u<1))break;
         if(x.Next==u)x.Advance();if(y.Next==u)y.Advance();if(z.Next==u)z.Advance();t=u;
       }
     }
     ax=bx;ay=by;az=bz;
   }
 }
 using var dest=new BinaryWriter(new GZipStream(File.Create("thin-"+tag+".gz"),CompressionLevel.Fastest));
 foreach(var k in ar)dest.Write(k);
 Console.WriteLine(tag);
}
struct Axis
{
 public readonly bool Valid => (uint)Index<count;
 public int Step,Index;
 public double Next;
 public bool Edge;
 int count;double a,d;
 public Axis(double v,double w,double h,int n){
   count=n;var limit=h*(1+64*2.2204460492503131e-16);
   a=(v/h+1)*(.5*n);d=(w-v)/h*(.5*n);Step=Math.Sign(d);
   Edge=Math.Abs(v)>=h*(1-64*2.2204460492503131e-16);
   Index=Math.Abs(v)>limit||Math.Abs(w)>limit?-1: (int)Math.Clamp(Step<0?Math.Ceiling(a)-1:Math.Floor(a),0,n-1);
   Next=Step==0?double.PositiveInfinity:((Step>0?Index+1:Index)-a)/d;
 }
 public void Advance(){Index+=Step; Next=((Step>0?Index+1:Index)-a)/d;}
}

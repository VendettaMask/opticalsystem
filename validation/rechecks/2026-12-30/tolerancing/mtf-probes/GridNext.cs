using System;
using System.Globalization;
using System.Reflection;
using System.IO;
using System.Linq;
using System.Text;
using ZOSAPI;
using ZOSAPI.Editors.MFE;
using ZOSAPI.Tools.Tolerancing;
class GridNext {
 static string root;
 static string D(double x){return x.ToString("R", CultureInfo.InvariantCulture);}
 static void Main(string[] args){
  CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
  root=Path.GetFullPath(args[1]);
  string api=args[0];
  AppDomain.CurrentDomain.AssemblyResolve+=(s,e)=>{
   var file=Path.Combine(api,new AssemblyName(e.Name).Name+".dll");
   return File.Exists(file)?Assembly.LoadFrom(file):null; };
  try{ Start(api,args.Skip(2).ToArray()); }catch(Exception e){Console.WriteLine(e.ToString());Environment.ExitCode=1;}
 }
 static void Start(string api,string[] cases){
  if(!ZOSAPI_NetHelper.ZOSAPI_Initializer.Initialize(api)) throw new Exception("Could not initialize");
  var app=new ZOSAPI_Connection().CreateNewApplication();
  if(app==null) throw new Exception("Cannot start ZOS");
  try{
   Console.WriteLine("OpticStudio {0}.{1}.{2} licensed={3}",app.ZOSMajorVersion,app.ZOSMinorVersion,app.ZOSSPVersion,app.IsValidLicenseForAPI);
   if(!app.IsValidLicenseForAPI) throw new Exception("API license unavailable");
   foreach(var choice in cases) try{CaptureOne(app.PrimarySystem,choice);}catch(Exception e){Console.WriteLine("FAILED "+choice+" "+e.Message);}
  }finally{app.CloseApplication();}
 }
 static void CaptureOne(IOpticalSystem sys,string choice){
  var spec=choice.Split('-');
  int sample=int.Parse(spec[0]),cycles=int.Parse(spec[1]);
  string dir=Path.Combine(root,choice);
  Directory.CreateDirectory(dir);
  int pos=int.Parse(spec[4]);
  var fname=Directory.GetFiles(dir).FirstOrDefault(x=>Path.GetFileName(x).StartsWith("MC",StringComparison.OrdinalIgnoreCase)&&Path.GetExtension(x).StartsWith(".zm",StringComparison.OrdinalIgnoreCase));
  if(fname==null) {Console.WriteLine(String.Join(", ",Directory.GetFiles(dir).Select(x=>Path.GetFileName(x)))); return;}
  sys.LoadFile(fname,false);
  var mfe=sys.MFE;
  using(var writer=new StreamWriter(Path.Combine(dir,"grid2.csv"))){
   for(int field=1;field<=4;field++) for(int w=0;w<=1;w++){
    var list=new System.Collections.Generic.List<string>{pos.ToString(),field.ToString(),w.ToString()};
    foreach(var mode in new[]{MeritOperandType.MTFT,MeritOperandType.MTFS,MeritOperandType.MTFA}) for(int dtype=0;dtype<=2;dtype++)
     list.Add(D(mfe.GetOperandValue(mode,2,w,field,50,1,dtype,0,0)));
    writer.WriteLine(string.Join(",",list));
   }
  }
 }
}

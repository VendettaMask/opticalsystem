using ZOSAPI.Editors.MFE;
using System;
using System.Globalization;
using System.Reflection;
using System.IO;
using System.Linq;
using System.Text;
using ZOSAPI;
using ZOSAPI.Tools.Tolerancing;
class Capture {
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
  string path=Path.Combine(dir,"Manufacturing.zmx");
  File.WriteAllText(path,"VERS 260127\r\nMODE SEQ\r\nUNIT MM\r\nENPD 10\r\nFTYP 0 0 1 1 0 0 0\r\nXFLN 0\r\nYFLN 0\r\nWAVM 1 0.5 1\r\nPWAV 1\r\nSURF 0\r\n  CURV 0\r\n  DISZ INFINITY\r\nSURF 1\r\n  STOP\r\n  TYPE PARAXIAL\r\n  CURV 0\r\n  PARM 1 1000\r\n  DISZ 1000\r\nSURF 2\r\n  CURV 0\r\n", Encoding.Unicode);
  sys.LoadFile(path,false);
  var mfe=sys.MFE;
  Console.WriteLine("Axial 0.1mm defocus, "+sys.LDE.NumberOfSurfaces+" / "+D(mfe.GetOperandValue(MeritOperandType.REAY,2,1,0,0,0,1,0,0)));
  using(var file=new StreamWriter(Path.Combine(dir,"otf.csv"))){
   foreach(int n in new[]{1,2}) for(int k=0;k<961;k++){
    double pv=k*.025,shift=1000*pv/(25-pv);
    sys.LDE.GetSurfaceAt(1).Thickness=1000+shift;
    var real=mfe.GetOperandValue(MeritOperandType.MTFT,n,1,1,0.03125,1,1,0,0);
    var low=mfe.GetOperandValue(MeritOperandType.MTFT,n,1,1,0.03125,0,1,0,0);
    file.WriteLine(n+","+D(pv)+","+D(real)+","+D(low));
   }
  }
 }
}

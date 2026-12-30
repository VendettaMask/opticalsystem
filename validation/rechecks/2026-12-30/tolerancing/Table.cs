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
  File.Copy(Path.Combine(root,"original.zmx"),path,true);
  sys.LoadFile(path,false);
  Console.WriteLine("Lens {0}, TDE={1}, LDE={2}, fields={3}, waves={4}",choice,sys.TDE.NumberOfOperands,sys.LDE.NumberOfSurfaces,sys.SystemData.Fields.NumberOfFields,sys.SystemData.Wavelengths.NumberOfWavelengths);

  sys.TDE.SaveToleranceFile(Path.Combine(dir,"Manufacturing.TOL"));
  Console.WriteLine("Saved TDE");
 }
}

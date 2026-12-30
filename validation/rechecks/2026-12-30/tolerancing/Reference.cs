using ZOSAPI.Wizards;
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
  File.Copy(Path.Combine(root,"original.zmx"),path,true);
  sys.LoadFile(path,false);
  Console.WriteLine("Lens {0}, TDE={1}, LDE={2}, fields={3}, waves={4}",choice,sys.TDE.NumberOfOperands,sys.LDE.NumberOfSurfaces,sys.SystemData.Fields.NumberOfFields,sys.SystemData.Wavelengths.NumberOfWavelengths);


  var mfe=sys.MFE;
  var wizard=mfe.SEQOptimizationWizard2;
  wizard.Criterion=CriterionTypes.Wavefront;
  wizard.Type=OptimizationTypes.RMS;
  wizard.Reference=ReferenceTypes.Centroid;
  wizard.UseGaussianQuadrature=true;
  wizard.Arms=PupilArmsCount.Arms_6;wizard.Rings=3;
  wizard.UseAllFields=true; wizard.StartAt=1;
  wizard.UseAirBoundaryValues=false;wizard.UseGlassBoundaryValues=false;
  wizard.AssumeAxialSymmetry=false;wizard.IgnoreLateralColor=false;
  wizard.AddFavoriteOperands=false;
  wizard.CommonSettings.Apply();
  Console.WriteLine("wizard="+D(mfe.CalculateMeritFunction()));
  mfe.SaveMeritFunction(Path.Combine(dir,"Wave.MF"));
  using(var file=new StreamWriter(Path.Combine(dir,"wizard.csv"))){
  for(int i=1;i<=mfe.NumberOfOperands;i++){
   var r=mfe.GetOperandAt(i);file.WriteLine(i+","+r.TypeName+","+D(r.Value)+","+D(r.Weight)+","+D(r.Contribution));
  }}
  using(var file=new StreamWriter(Path.Combine(dir,"mtf.csv"))){
   foreach(int grid in new[]{0,1})foreach(int n in new[]{1,2,3,4})foreach(int field in new[]{1,2,3,4})
    foreach(var kind in new[]{MeritOperandType.GMTA,MeritOperandType.MTFA,MeritOperandType.GMTS,MeritOperandType.GMTT,MeritOperandType.MTFS,MeritOperandType.MTFT}){
     var geo=kind.ToString().StartsWith("G");
     var m=mfe.GetOperandValue(kind,n,0,field,50,geo?0:grid,geo?grid:0,0,0);
     file.WriteLine(grid+","+n+","+field+","+kind+","+D(m));
    }
  }
  var t=sys.Tools.OpenTolerancing();try{t.Save(Path.Combine(dir,"Default.TOL"));}finally{t.Close();}
 }
}

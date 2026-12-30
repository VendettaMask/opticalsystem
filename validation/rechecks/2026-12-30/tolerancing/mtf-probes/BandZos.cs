using System;
using System.Globalization;
using System.Reflection;
using System.IO;
using System.Linq;
using System.Text;
using ZOSAPI;
using ZOSAPI.Editors.MFE;
using ZOSAPI.Tools.Tolerancing;
class BandZos {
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
  int pos=int.Parse(spec[4]);
  var lines=File.ReadAllLines(Path.Combine(root,"original.zmx")).Where(r=>!r.StartsWith("TCMM")).ToList();
  var tol=lines.Where(r=>r.StartsWith("TOL ")).ElementAt(pos+1).Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
  tol[5]=D(double.Parse(tol[4])+1e-12);
  var n=lines.FindIndex(r=>r.StartsWith("TOL "));
  lines.RemoveAll(r=>r.StartsWith("TOL "));
  lines.Insert(n,string.Join(" ",tol));
  File.WriteAllLines(path,lines,Encoding.Unicode);
  sys.LoadFile(path,false);
  Console.WriteLine(string.Join(" ",tol)+" count="+sys.TDE.NumberOfOperands);
  var t=sys.Tools.OpenTolerancing();
  try{
   t.SetupMode=SetupModes.Sensitivity;
   t.SetupPolynomial=SetupPolynomials.None;
   t.SetupCache=SetupCaches.RecomputeAll;
   t.SetupChange=SetupChanges.LinearDifference;
   t.Criterion=(Criterions)Enum.Parse(typeof(Criterions),spec[3]); if(spec[3].Contains("MTF")) t.MTFFrequency=50;
   t.CriterionField=spec.Length>=3 ? (CriterionFields)Enum.Parse(typeof(CriterionFields),spec[2]) : CriterionFields.UserDefined;
   t.CriterionComp=spec.Contains("focus")?CriterionComps.ParaxialFocus:spec.Contains("od")?CriterionComps.OptimizeAll_OD:cycles==0?CriterionComps.None:CriterionComps.OptimizeAll_DLS;
   Console.WriteLine("samples: "+String.Join(",",Enumerable.Range(0,t.NumberOfCriterionSamplings).Select(i=>i+"="+t.GetCriterionSampleAt(i))));
   Console.WriteLine("cycles: "+String.Join(",",Enumerable.Range(0,t.NumberOfCriterionCycles).Select(i=>i+"="+t.GetCriterionCycleAt(i))));
   t.CriterionSampling=sample;
   if(cycles>0)t.CriterionCycle=cycles;
   t.NumberOfRuns=1;t.NumberToSave=1;t.IsShowDescriptionsUsed=true;t.IsShowCompensatorsUsed=true;t.IsHideAllButWorstUsed=false;
   t.IsSeperateFieldConfigurationsUsed=spec.Contains("split");t.IsForceRayAimingUsed=false;
   t.OutputFile="results.txt";
   t.SaveTolDataFile=true;t.TolDataFile="results.ztd";t.OpenDataViewer=false;
   Console.WriteLine("Settings: sampling={0} idx={1} cycles={2} idx={3} runs={4} comp={5} field={6} output={7}",t.CriterionSampling,t.CriterionSamplingIndex,t.CriterionCycle,t.CriterionCycleIndex,t.NumberOfRuns,t.CriterionComp,t.CriterionField,t.OutputFile);
   Console.WriteLine("Run={0} err={1} result={2}",t.RunAndWaitForCompletion(),t.ErrorMessage,t.ResultFilename);
   if(File.Exists(t.ResultFilename))File.Copy(t.ResultFilename,Path.Combine(dir,"report.txt"),true);
  }finally{t.Close();}
  var fname=Directory.GetFiles(dir).FirstOrDefault(x=>Path.GetFileName(x).StartsWith("MC",StringComparison.OrdinalIgnoreCase)&&Path.GetExtension(x).StartsWith(".zm",StringComparison.OrdinalIgnoreCase));
  if(fname==null) {Console.WriteLine(String.Join(", ",Directory.GetFiles(dir).Select(x=>Path.GetFileName(x)))); return;}
  sys.LoadFile(fname,false);
  var mfe=sys.MFE;
  using(var writer=new StreamWriter(Path.Combine(dir,"bands.csv"))){
   for(int field=1;field<=4;field++) for(int w=0;w<=13;w++){
    var list=new System.Collections.Generic.List<string>{pos.ToString(),field.ToString(),w.ToString()};
    foreach(var mode in new[]{MeritOperandType.MTFT,MeritOperandType.MTFS,MeritOperandType.MTFA}) for(int dtype=0;dtype<=2;dtype++)
     list.Add(D(mfe.GetOperandValue(mode,1,w,field,50,0,dtype,0,0)));
    writer.WriteLine(string.Join(",",list));
   }
  }
 }
}

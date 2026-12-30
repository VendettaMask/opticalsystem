using System;
using System.Globalization;
using System.Reflection;
using System.IO;
using System.Linq;
using System.Text;
using ZOSAPI;
using ZOSAPI.Tools.Tolerancing;
class Systems {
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
  string dir=Path.Combine(root,"systems",choice);
  Directory.CreateDirectory(dir);
  string path=Path.Combine(dir,"Manufacturing.zmx");
  string id=spec[4];
  string file=id=="Cooke"?"Objectives/Cooke 40 degree field.zmx":id=="Asphere"?"Objectives/Even Asphere.zmx":"Zoom systems/Zoom lens.zmx";
  string lens=File.ReadAllText(Path.Combine(root,"../../src/OpticalSystemDesign.App/Assets/SequentialExamples",file));
  string tol=id=="Cooke"?"TOL TRAD 1 0 -0.02 0.02 0 0 0 0 0|TOL TTHI 1 2 -0.02 0.02 0 0 0 0 0|TOL TEDX 1 2 -0.01 0.01 0 0 0 0 0|TOL TETY 1 2 -0.02 0.02 0 0 0 0 0":
   id=="Asphere"?"TOL TRAD 2 0 -0.02 0.02 0 0 0 0 0|TOL TPAR 2 2 -1E-8 1E-8 0 0 0 0 0|TOL TCON 2 0 -0.001 0.001 0 0 0 0 0|TOL TEDX 2 3 -0.01 0.01 0 0 0 0 0":
   "TOL TRAD 2 0 -0.02 0.02 0 0 0 0 0|TOL TTHI 2 3 -0.02 0.02 0 0 0 0 0|TOL TEDX 2 3 -0.01 0.01 0 0 0 0 0|TOL TETY 2 3 -0.02 0.02 0 0 0 0 0";
  lens=System.Text.RegularExpressions.Regex.Replace(lens,@"(?m)^(TOL |TCMM ).*\r?\n","");
  lens=lens.Replace("MNUM ",tol.Replace("|","\r\n")+"\r\nMNUM ");
  if(id.StartsWith("Zoom"))lens=lens.Replace("MNUM 3 1","MNUM 3 "+id.Substring(4));
  if(spec.Contains("asym"))lens=lens.Replace("XFLN 0 0 0","XFLN 0 3 -7").Replace("YFLN 0 14 20","YFLN 0 12 16");
  File.WriteAllText(path,lens,Encoding.Unicode);
  sys.LoadFile(path,false);
  Console.WriteLine("Lens {0}, TDE={1}, LDE={2}, fields={3}, waves={4}",choice,sys.TDE.NumberOfOperands,sys.LDE.NumberOfSurfaces,sys.SystemData.Fields.NumberOfFields,sys.SystemData.Wavelengths.NumberOfWavelengths);

  using(var table=new StreamWriter(Path.Combine(dir,"tdedata.csv"))){
    table.WriteLine("row,type,p1,p2,p3,min,max,active,ignore");
    for(int i=1;i<=sys.TDE.NumberOfOperands;i++){
     var r=sys.TDE.GetOperandAt(i);
     table.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7},{8}",i,r.TypeName,r.Param1,r.Param2,r.Param3,D(r.Min),D(r.Max),r.IsActive,r.IgnoreThisOperandDuringTolerancing);
    }
  }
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
   Console.WriteLine("configs: "+String.Join(",",Enumerable.Range(0,t.NumberOfCriterionConfigurations).Select(i=>i+"="+t.GetCriterionConfigurationAt(i))));
   if(id.StartsWith("Zoom"))t.CriterionConfiguration=int.Parse(id.Substring(4));
   Console.WriteLine("Selected "+t.CriterionConfiguration+" index="+t.CriterionConfigurationIndex);
   t.CriterionSampling=sample;
   if(cycles>0)t.CriterionCycle=cycles;
   t.NumberToSave=0;t.NumberOfRuns=0;t.IsShowDescriptionsUsed=true;t.IsShowCompensatorsUsed=true;t.IsHideAllButWorstUsed=false;
   t.IsSeperateFieldConfigurationsUsed=spec.Contains("split");t.IsForceRayAimingUsed=false;
   t.OutputFile="results.txt";
   t.SaveTolDataFile=true;t.TolDataFile="results.ztd";t.OpenDataViewer=false;
   Console.WriteLine("Settings: sampling={0} idx={1} cycles={2} idx={3} runs={4} comp={5} field={6} output={7}",t.CriterionSampling,t.CriterionSamplingIndex,t.CriterionCycle,t.CriterionCycleIndex,t.NumberOfRuns,t.CriterionComp,t.CriterionField,t.OutputFile);
   Console.WriteLine("Run={0} err={1} result={2}",t.RunAndWaitForCompletion(),t.ErrorMessage,t.ResultFilename);
   if(File.Exists(t.ResultFilename))File.Copy(t.ResultFilename,Path.Combine(dir,"report.txt"),true);
  }finally{t.Close();}
  var view=sys.Tools.OpenToleranceDataViewer();
  try{
   Console.WriteLine("Viewer "+view.FileName+" files="+String.Join(",",view.GetToleranceFiles()));
   if(File.Exists(Path.Combine(dir,"results.ztd"))) view.FileName=Path.Combine(dir,"results.ztd"); else view.UseSystemTolerances();
   Console.WriteLine("Viewer run={0} error={1}",view.RunAndWaitForCompletion(),view.ErrorMessage);
   var s=view.SensitivityData;
   if(s==null){Console.WriteLine("No binary sensitivity data available");return;}
   Console.WriteLine("Sensitivity criteria={0},rows={1} comps={2}",s.NumberOfCriteria,s.NumberOfResultOperands,s.NumberOfCompensators);
   using(var output=new StreamWriter(Path.Combine(dir,"raw.csv"),false,Encoding.UTF8)){
    output.WriteLine("position,type,min,max,criterion,nominal,delta_min,delta_max");
    for(int j=0;j<s.NumberOfCriteria;j++){
     var c=s.GetCriterion(j);
     Console.WriteLine("Criterion {0} {1} operands={2}",c.Name,D(c.NominalValue),c.NumberOfOperands);
     for(int i=0;i<s.NumberOfResultOperands;i++){
      var op=s.GetOperand(i);
      var effect=op.GetEffectOnCriterion(j);
      output.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7}",i,op.OperandType,D(op.Minimum),D(op.Maximum),j,D(c.NominalValue),D(effect.EstimatedChangeMinimum),D(effect.EstimatedChangeMaximum));
     }
    }
   }
  }catch(Exception ex){Console.WriteLine("Viewer: "+ex);}finally{view.Close();}
 }
}

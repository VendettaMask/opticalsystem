using System;
using System.Globalization;
using System.Reflection;
using System.IO;
using System.Linq;
using System.Text;
using ZOSAPI;
using ZOSAPI.Tools.Tolerancing;
class CriterionMC {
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
   foreach(var choice in cases) CaptureOne(app.PrimarySystem,choice);
  }finally{app.CloseApplication();}
 }
 static void CaptureOne(IOpticalSystem sys,string choice){
  var spec=choice.Split('-');
  int sample=int.Parse(spec[0]),cycles=int.Parse(spec[1]);
  string dir=Path.Combine(root,"critmc",choice);
  Directory.CreateDirectory(dir);
  string path=Path.Combine(dir,"Manufacturing.zmx");
  File.Copy(Path.Combine(root,"original.zmx"),path,true);
  sys.LoadFile(path,false);
  Console.WriteLine("Lens {0}, TDE={1}, LDE={2}, fields={3}, waves={4}",choice,sys.TDE.NumberOfOperands,sys.LDE.NumberOfSurfaces,sys.SystemData.Fields.NumberOfFields,sys.SystemData.Wavelengths.NumberOfWavelengths);
  if(sys.TDE.NumberOfOperands!=50)throw new Exception("TDE mismatch");
  var s5=sys.LDE.GetSurfaceAt(5);
  Console.WriteLine("Before: {0}, R5={1}", s5.RadiusCell.Solve,D(s5.Radius));
  if(spec.Length>2 && (spec[2]=="fixed" || spec[2]=="both")) {
   if(!s5.RadiusCell.MakeSolveFixed())throw new Exception("cannot fix S5");
   Console.WriteLine("After: {0}, R5={1}",s5.RadiusCell.Solve,D(s5.Radius));
  }
  Console.WriteLine("Before gap: {0}, T5={1}", s5.ThicknessCell.Solve,D(s5.Thickness));
  if(spec.Length>2 && (spec[2]=="gap" || spec[2]=="both")) {
   if(!s5.ThicknessCell.MakeSolveFixed())throw new Exception("cannot fix gap 5");
   Console.WriteLine("After gap: {0}, T5={1}", s5.ThicknessCell.Solve,D(s5.Thickness));
  }
  using(var table=new StreamWriter(Path.Combine(dir,"tdedata.csv"))){
    table.WriteLine("row,type,p1,p2,p3,min,max,active,ignore");
    for(int i=1;i<=sys.TDE.NumberOfOperands;i++){
     var r=sys.TDE.GetOperandAt(i);
     table.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7},{8}",i,r.TypeName,r.Param1,r.Param2,r.Param3,D(r.Min),D(r.Max),r.IsActive,r.IgnoreThisOperandDuringTolerancing);
    }
  }
  if(spec.Length==6){
   var keep=spec[5].Split('_').Select(int.Parse).ToArray();
   for(int i=1;i<=50;i++) if(i!=2&&!keep.Contains(i))sys.TDE.GetOperandAt(i).IgnoreThisOperandDuringTolerancing=true;
  }
  var t=sys.Tools.OpenTolerancing();
  try{
   t.SetupMode=SetupModes.SkipSensitivity;
   t.SetupPolynomial=SetupPolynomials.None;
   t.SetupCache=SetupCaches.RecomputeAll;
   t.SetupChange=SetupChanges.LinearDifference;
   t.Criterion=(Criterions)Enum.Parse(typeof(Criterions),spec[4]); if(spec[4].Contains("MTF"))t.MTFFrequency=50;
   t.CriterionField=CriterionFields.UserDefined;
   t.CriterionComp=cycles==0?CriterionComps.None:CriterionComps.OptimizeAll_DLS;
   t.CriterionSampling=sample;
   if(cycles>0)t.CriterionCycle=cycles;
   t.MonteCarloStatistic=MonteCarloStatistics.Normal;t.NumberOfRuns=int.Parse(spec[2]);t.NumberToSave=spec.Length>3?int.Parse(spec[3]):0;t.IsSaveBestWorstUsed=false;t.IsShowDescriptionsUsed=true;t.IsShowCompensatorsUsed=true;t.IsHideAllButWorstUsed=false;
   t.IsSeperateFieldConfigurationsUsed=false;t.IsForceRayAimingUsed=false;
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
   var m=view.MonteCarloData;
   if(m==null)throw new Exception("no MC data");
   var x=m.Values;
   Console.WriteLine("MC rows={0} cols={1}",x.Rows,x.Cols);
   Export(dir,"values",x);
   File.WriteAllText(Path.Combine(dir,"summary.txt"),view.Summary);
   using(var w=new StreamWriter(Path.Combine(dir,"metadata.txt"))){
    for(int j=0;j<x.Cols;j++){
      var c=m.GetMetadata(j);
      w.Write("{0}: {1} ",j,c.IsOperand?c.GetOperandType().ToString():c.Name.ToString());
      for(int k=0;k<c.NumberOfParameters;k++){
        var p=c.GetParameter(k);
        w.Write("{0}={1} ",p.Name,p.IsInt?p.IntValue.ToString():p.IsDouble?D(p.DoubleValue):p.StringValue);
      }
      w.WriteLine();
      var stats=c.SummaryStatistics;
      if(stats!=null)w.WriteLine("  stats: {0},mean={1},sd={2},min={3},max={4}",stats.SampleSize,D(stats.Mean),D(stats.PopulationStandardDeviation),D(stats.Minimum),D(stats.Maximum));
      if(c.IsOperand&&c.GetOperandType().ToString().ToUpper().Contains("TEZI")){
        var te=c.AsTeziData();
        if(te!=null)Export(dir,"tezi"+j,te.Coefficients);
      }
    }
   }
  }finally{view.Close();}
 }
 static void Export(string dir,string name,ZOSAPI.Common.IMatrixData matrix){
   var a=matrix.Data;
   Console.WriteLine(name+" "+a.GetLength(0)+"x"+a.GetLength(1));
   using(var w=new StreamWriter(Path.Combine(dir,name+".csv"),false,Encoding.UTF8)){
     for(int i=0;i<a.GetLength(0);i++){
      for(int j=0;j<a.GetLength(1);j++){if(j>0)w.Write(",");w.Write(D(a[i,j]));}
      w.WriteLine();
     }
   }
 }
}

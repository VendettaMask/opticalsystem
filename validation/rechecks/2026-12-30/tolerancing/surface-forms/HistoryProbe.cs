using System;
using System.Globalization;
using System.Reflection;
using System.IO;
using System.Linq;
using System.Text;
using ZOSAPI;
using ZOSAPI.Tools.Tolerancing;
class HistoryProbe {
 static string key="OSD_probe_"+Guid.NewGuid().ToString("N").Substring(0,8);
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
   string script=Path.Combine(app.ZemaxDataDir,"Tolerance",key+".TSC");
   using(var h=new FileStream(script, FileMode.CreateNew, FileAccess.Write))
    using(var w=new StreamWriter(h,Encoding.ASCII))w.WriteLine("GETMERIT\r\nSAVE 9183\r\nSAVE 9184\r\nSAVE 9185\r\nSAVE 9186\r\nSAVE 9187\r\nSAVE 9188\r\nREPORT \"F\" 0");
   try{ foreach(var choice in cases) try{CaptureOne(app.PrimarySystem,choice);}catch(Exception e){Console.WriteLine("FAILED "+choice+" "+e.Message);}
   }finally{ File.Delete(script); }
  }finally{app.CloseApplication();}
 }
 static void CaptureOne(IOpticalSystem sys,string choice){
  var spec=choice.Split('-');
  int sample=int.Parse(spec[0]),cycles=int.Parse(spec[1]);
  string dir=Path.Combine(root,"history",choice);
  Directory.CreateDirectory(dir);
  string path=Path.Combine(dir,"Manufacturing.zmx");
  string kind=spec[4];
  string lens=File.ReadAllText(Path.Combine(root,"original.zmx"));
  string amount=kind=="TEZI"?"0.00001":kind=="TEXI"?"1":"100";
  bool z=kind=="TEZI"||kind=="TEXI";
  int lo=z?int.Parse(spec[6]):0,hi=z?int.Parse(spec[5]):0;
  string tol="TOL "+kind+"   1   "+lo+" -"+amount+" "+amount+"   "+hi+" 0 0 0 0\r\n";
  lens=System.Text.RegularExpressions.Regex.Replace(lens,@"(?m)^(TOL |TCMM ).*\r?\n","");
  lens=lens.Replace("MNUM ", "TOL TWAV   0   0 0.6328 0.0   0 0 0 0 0\r\n"+tol+"MNUM ");
  if(spec.Last()=="joint") lens=lens.Replace("MNUM ","TOL ISOC 1 0 -40 40 0 0 0 0 0\r\nMNUM ");
  if(spec.Last()=="reverse") lens=lens.Replace("TOL ISOB","TOL ISOC 1 0 -40 40 0 0 0 0 0\r\nTOL ISOB");
  if(spec.Last()=="small") lens=lens.Replace("-100 100","-40 40");
  File.WriteAllText(path,lens,Encoding.Unicode);
  sys.LoadFile(path,false);
  Console.WriteLine("Lens {0}, TDE={1}, LDE={2}, fields={3}, waves={4}",choice,sys.TDE.NumberOfOperands,sys.LDE.NumberOfSurfaces,sys.SystemData.Fields.NumberOfFields,sys.SystemData.Wavelengths.NumberOfWavelengths);

  var s5=sys.LDE.GetSurfaceAt(5);
  Console.WriteLine("Before: {0}, R5={1}", s5.RadiusCell.Solve,D(s5.Radius));
  if(spec.Length>2 && spec[2]=="fixed") {
   if(!s5.RadiusCell.MakeSolveFixed())throw new Exception("cannot fix S5");
   Console.WriteLine("After: {0}, R5={1}",s5.RadiusCell.Solve,D(s5.Radius));
  }
  using(var table=new StreamWriter(Path.Combine(dir,"tdedata.csv"))){
    table.WriteLine("row,type,p1,p2,p3,min,max,active,ignore");
    for(int i=1;i<=sys.TDE.NumberOfOperands;i++){
     var r=sys.TDE.GetOperandAt(i);
     table.WriteLine("{0},{1},{2},{3},{4},{5},{6},{7},{8}",i,r.TypeName,r.Param1,r.Param2,r.Param3,D(r.Min),D(r.Max),r.IsActive,r.IgnoreThisOperandDuringTolerancing);
    }
  }
  var t=sys.Tools.OpenTolerancing();
  string last="";
  int n=0;
  var timer=new System.Threading.Timer(delegate(object o){
    lock(t){
     try {
       string file=Path.Combine(dir,"TSAV9183.zmx");
       if(!File.Exists(file))return;
       string next=File.ReadAllText(file);
       if(next.IndexOf("MNUM ")==-1 || next==last)return;
       last=next;
       File.WriteAllText(Path.Combine(dir,"capture"+(++n)+".zmx"),next,Encoding.Unicode);
     }catch(IOException){}
    }
  },null,0,2);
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
   t.NumberOfRuns=0;t.NumberToSave=0;
   t.Criterion=Criterions.UserScript;
   var scripts=Enumerable.Range(0,t.NumberOfCriterionScripts).Select(i=>t.GetCriterionScriptAt(i)).ToArray();
   Console.WriteLine("Scripts="+String.Join(";",scripts));
   var index=Array.FindIndex(scripts,name=>name.ToUpperInvariant().Contains(key.ToUpperInvariant()));
   if(index<0)throw new Exception("No script found");
   t.CriterionScriptIndex=index;t.IsShowDescriptionsUsed=true;t.IsShowCompensatorsUsed=true;t.IsHideAllButWorstUsed=false;
   t.IsSeperateFieldConfigurationsUsed=spec.Contains("split");t.IsForceRayAimingUsed=false;
   t.OutputFile="results.txt";
   t.SaveTolDataFile=true;t.TolDataFile="results.ztd";t.OpenDataViewer=false;
   Console.WriteLine("Settings: sampling={0} idx={1} cycles={2} idx={3} runs={4} comp={5} field={6} output={7}",t.CriterionSampling,t.CriterionSamplingIndex,t.CriterionCycle,t.CriterionCycleIndex,t.NumberOfRuns,t.CriterionComp,t.CriterionField,t.OutputFile);
   Console.WriteLine("Run={0} err={1} result={2}",t.RunAndWaitForCompletion(),t.ErrorMessage,t.ResultFilename);
   if(File.Exists(t.ResultFilename))File.Copy(t.ResultFilename,Path.Combine(dir,"report.txt"),true);
  }finally{timer.Dispose(); t.Close();}
  var view=sys.Tools.OpenToleranceDataViewer();
  try{
   Console.WriteLine("Viewer "+view.FileName+" files="+String.Join(",",view.GetToleranceFiles()));
   if(File.Exists(Path.Combine(dir,"results.ztd"))) view.FileName=Path.Combine(dir,"results.ztd"); else view.UseSystemTolerances();
   Console.WriteLine("Viewer run={0} error={1}",view.RunAndWaitForCompletion(),view.ErrorMessage);
   if(view.MonteCarloData!=null)Export(dir,"values",view.MonteCarloData.Values);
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

// Offline, independent OpticStudio 2026 R1 acquisition. Never attach to a user session.
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Globalization;
using System.Collections.Generic;
using ZOSAPI;
using ZOSAPI.Editors.LDE;
using ZOSAPI.Editors.MFE;

internal class Native
{
    [STAThread]
    static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e) {
            string path = Path.Combine(args[0], new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(path) ? Assembly.LoadFrom(path) : null;
        };
        Directory.CreateDirectory(args[1]);
        Run(args[0], Path.GetFullPath(args[1]), args[2]);
    }
    static string F(double value) { return value.ToString("G17", CultureInfo.InvariantCulture); }
    static void Run(string api, string dir, string source)
    {
        if (!ZOSAPI_NetHelper.ZOSAPI_Initializer.Initialize(api)) throw new Exception("Cannot initialize");
        var app = new ZOSAPI_Connection().CreateNewApplication();
        try
        {
            Console.WriteLine("Version {0}.{1}.{2} Valid: {3}",app.ZOSMajorVersion, app.ZOSMinorVersion, app.ZOSSPVersion, app.IsValidLicenseForAPI);
            if (!app.IsValidLicenseForAPI || app.ZOSMajorVersion != 26 || app.ZOSMinorVersion != 1) throw new Exception("Wrong license/version");
            var s = app.PrimarySystem;
            var csv = new List<string> {"case,config,T,P,surface,radius,ct,sd,msd,tce,index,effl,rayY,par2"};
            foreach (string name in new[]{"flat","zero","al","asphere","doublet","mount","lowpressure"})
            {
                s.New(false);
                if(name=="doublet")
                {
                    string copy=Path.Combine(dir,"source.zmx");
                    File.Copy(source,copy,true);
                    if(!s.LoadFile(copy,false)) throw new Exception("Load failed");
                    for(int i=1;i<4;i++) s.LDE.GetSurfaceAt(i).RadiusCell.MakeSolveFixed();
                }
                else
                {
                    s.SystemData.Aperture.ApertureValue=10;
                    s.SystemData.Wavelengths.GetWavelength(1).Wavelength=0.589;
                    s.LDE.GetSurfaceAt(0).Thickness=double.PositiveInfinity;
                    for (int i=2;i<=4;i++) s.LDE.InsertNewSurfaceAt(i);
                    for (int i=1;i<=4;i++)
                    {
                        var lens=s.LDE.GetSurfaceAt(i);
                        if(name=="asphere" && i==2)
                        {
                            lens.ChangeType(lens.GetSurfaceTypeSettings(SurfaceType.EvenAspheric));
                            lens.GetSurfaceCell(SurfaceColumn.Par2).DoubleValue=1e-6;
                        }
                        lens.Radius=name=="flat"?double.PositiveInfinity:new[]{0d,70,-60,85,-90}[i];
                        lens.Thickness=new[]{0d,6,5,4,35}[i];
                        if(i==1||i==3) lens.Material="N-BK7";
                        lens.SemiDiameterCell.MakeSolveFixed();
                        lens.SemiDiameter=i<=2?10:12;
                        if(name=="mount")
                        {
                            lens.ChipZoneCell.MakeSolveFixed();
                            lens.ChipZone=i<=2?0.5:0.75;
                            lens.MechanicalSemiDiameterCell.MakeSolveFixed();
                            lens.MechanicalSemiDiameter=i<=2?12:15;
                        }
                        if(i==2) lens.TCE=name=="zero"?0:23.6;
                        if(i==4) lens.TCE=12;
                    }
                }
                s.SystemData.Environment.AdjustIndexToEnvironment=true;
                s.SystemData.Environment.Temperature=20;
                s.SystemData.Environment.Pressure=name=="lowpressure"?0.5:1;
                s.UpdateStatus();
                s.SaveAs(Path.Combine(dir,name+"-base.zmx"));
                s.MCE.RunTool_MakeThermal(0,2,-40,80,false);
                Console.WriteLine("{0} config={1} rows={2}",name,s.MCE.NumberOfConfigurations,s.MCE.NumberOfOperands);
                for(int c=1;c<=s.MCE.NumberOfConfigurations;c++)
                {
                    s.MCE.SetCurrentConfiguration(c);
                    Console.WriteLine("{0} {1} {2}",c,s.UpdateStatus(),s.SystemData.Environment.Temperature);
                    int wave=name=="doublet"?2:1;
                    int count=s.LDE.NumberOfSurfaces;
                    double efl=s.MFE.GetOperandValue(MeritOperandType.EFFL,wave,0,0,0,0,0,0,0);
                    double y=s.MFE.GetOperandValue(MeritOperandType.REAY,count-1,wave,0,0,0,.7,0,0);
                    for(int i=1;i<count-1;i++)
                    {
                        var a=s.LDE.GetSurfaceAt(i);
                        double[] n=new double[s.SystemData.Wavelengths.NumberOfWavelengths];
                        s.LDE.GetIndex(i,n.Length,n);
                        csv.Add(string.Join(",",name,c,F(s.SystemData.Environment.Temperature),F(s.SystemData.Environment.Pressure),
                            i,F(a.Radius),F(a.Thickness),F(a.SemiDiameter),F(a.MechanicalSemiDiameter),F(a.TCE),F(n[wave-1]),F(efl),F(y),
                            name=="asphere" && i==2 ? F(a.GetSurfaceCell(SurfaceColumn.Par2).DoubleValue):"0"));
                    }
                    File.WriteAllLines(Path.Combine(dir,"native.csv"),csv);
                }
                s.MCE.SetCurrentConfiguration(1);
                s.SaveAs(Path.Combine(dir,name+"-mce.zmx"));
            }
        }
        finally { if(app!=null) app.CloseApplication(); }
    }
}

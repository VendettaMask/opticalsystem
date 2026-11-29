using System;
using System.IO;
using System.Reflection;
using System.Collections.Generic;
using System.Web.Script.Serialization;
using ZOSAPI;
using ZOSAPI.Editors.LDE;

internal static class PrismChiefCapture
{
    [STAThread]
    private static int Main(string[] args)
    {
        string api=args[0];
        AppDomain.CurrentDomain.AssemblyResolve += delegate(object sender, ResolveEventArgs e)
        {
            string path=Path.Combine(api,new AssemblyName(e.Name).Name+".dll"); return File.Exists(path)?Assembly.LoadFrom(path):null;
        };
        return Run(api,args[1],args[2]);
    }
    private static int Run(string api,string file,string output)
    {
        IZOSAPI_Application app=null; var json=new JavaScriptSerializer { MaxJsonLength=int.MaxValue };
        try
        {
            if(!ZOSAPI_NetHelper.ZOSAPI_Initializer.Initialize(api)) throw new Exception("Initialization failed");
            app=new ZOSAPI_Connection().CreateNewApplication();
            if(app==null || !app.IsValidLicenseForAPI) throw new Exception("No independent API license");
            var system=app.PrimarySystem; var results=new List<object>();
            double[][] offsets={new[]{0d,0d,0d},new[]{.025,0d,0d},new[]{0d,-.025,0d},new[]{0d,0d,.025},new[]{.02,-.015,.01}};
            int[] variables={2,5,11};
            foreach(var delta in offsets)
            {
                if(!system.LoadFile(file,false)) throw new Exception("Cannot load original prescription");
                for(int index=0;index<3;index++)
                {
                    var cell=system.LDE.GetSurfaceAt(variables[index]).GetSurfaceCell(SurfaceColumn.Par3);
                    cell.DoubleValue+=delta[index];
                }
                system.UpdateStatus();
                var rows=new List<object>();
                for(int surface=1;surface<system.LDE.NumberOfSurfaces;surface++)
                {
                    double r11,r12,r13,r21,r22,r23,r31,r32,r33,x,y,z;
                    if(!system.LDE.GetGlobalMatrix(surface,out r11,out r12,out r13,out r21,out r22,out r23,out r31,out r32,out r33,out x,out y,out z))
                        throw new Exception("Cannot read global matrix");
                    var row=system.LDE.GetSurfaceAt(surface);
                    var values=row.Type==SurfaceType.CoordinateBreak?new double[5]:new double[0];
                    for(int i=0;i<values.Length;i++) values[i]=row.GetSurfaceCell((SurfaceColumn)((int)SurfaceColumn.Par1+i)).DoubleValue;
                    rows.Add(new { Surface=surface,Type=row.TypeName,Parameters=values,Origin=new[]{x,y,z},Rotation=new[]{r11,r12,r13,r21,r22,r23,r31,r32,r33} });
                }
                results.Add(new { Delta=delta,Surfaces=rows });
            }
            File.WriteAllText(output,json.Serialize(new { Scope="Original prism chief-ray solves and coordinate matrices; independent API server",Version=app.OpticStudioVersion,Cases=results }));
            return 0;
        }
        catch(Exception e){File.WriteAllText(output,json.Serialize(new { Error=e.ToString() }));return 1;}
        finally{if(app!=null)app.CloseApplication();}
    }
}

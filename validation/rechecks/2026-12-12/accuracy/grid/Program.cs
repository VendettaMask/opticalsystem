using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;

var folder=Path.GetFullPath(args[0]);
AssemblyLoadContext.Default.Resolving += (c,n) => File.Exists(Path.Combine(folder,n.Name+".dll"))
    ? c.LoadFromAssemblyPath(Path.Combine(folder,n.Name+".dll")) : null;
Run(args[1]);

[MethodImpl(MethodImplOptions.NoInlining)]
static void Run(string file)
{
    var optic=new ZemaxZmxImporter().ImportFileAsync(Path.GetFullPath(file)).GetAwaiter().GetResult();
    var field=optic.SurfaceGroup.Items.Select(s=>s.MaterialAfter).OfType<GradientIndexMaterial>()
        .Select(m=>m.Profile).OfType<GridGradientIndexProfile>().First();
    var sample=typeof(GridGradientIndexProfile).GetMethod("PropagationSample",BindingFlags.Instance|BindingFlags.NonPublic)!
        .CreateDelegate<Func<Vector3D,double,SpatialIndexSample>>(field);
    var random=new Random(430);
    var points=Enumerable.Range(0,262144).Select(i=>new Vector3D(
        field.Origin.X+random.NextDouble()*(field.Nx-1)*field.Spacing.X,
        field.Origin.Y+random.NextDouble()*(field.Ny-1)*field.Spacing.Y,
        field.Origin.Z+random.NextDouble()*(field.Nz-1)*field.Spacing.Z)).ToArray();
    var data=new SpatialIndexSample[points.Length];
    var wavelengths=optic.Wavelengths.Select(w=>w.Nanometers).Take(3).ToArray();
    var times=new List<object>();
    foreach(var workers in new[]{1,8})
    {
        var durations=new List<double>();
        string hash=null;
        for(int k=0;k<6;k++)
        {
            var timer=Stopwatch.StartNew();
            Parallel.For(0,workers,new ParallelOptions{MaxDegreeOfParallelism=workers},lane=>{
                for(int i=lane*data.Length/workers;i<(lane+1)*data.Length/workers;i++)
                    data[i]=sample(points[i],wavelengths[i%wavelengths.Length]);
            });
            timer.Stop();
            if(k>0) durations.Add(timer.Elapsed.TotalMilliseconds);
            var current=Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(data.AsSpan())));
            if(hash!=null&&current!=hash)throw new Exception("Repeated calculation changed");
            hash=current;
        }
        times.Add(new{workers,hash,durations,median=durations.Order().ElementAt(2)});
    }
    Console.WriteLine(JsonSerializer.Serialize(new{core=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(typeof(GridGradientIndexProfile).Assembly.Location))),
        points=points.Length,wavelengths,times},new JsonSerializerOptions{WriteIndented=true}));
}

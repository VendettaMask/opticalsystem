using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Visualization;

internal static class MixedSystemCheck
{
    public static async Task Run(string root, string reference, string output, bool captureStages = false)
    {
        using var baseline = JsonDocument.Parse(await File.ReadAllTextAsync(reference));
        var rows = new Dictionary<string, object>();
        foreach (var file in baseline.RootElement.EnumerateObject())
        {
            try
            {
                var path = Path.Combine(root, file.Name);
                var intake = ZemaxNonSequentialReader.Read(path).OpenDocument();
                var source = intake.ZemaxSource ?? throw new InvalidDataException("Editable mixed prescription missing.");
                if (file.Value.TryGetProperty("edit", out var edit) && edit.ValueKind == JsonValueKind.Object)
                {
                    intake = source.EditNumericCell(edit.GetProperty("number").GetInt32(), edit.GetProperty("column").GetInt32(),
                        edit.GetProperty("value").GetDouble()).OpenDocument();
                    source = intake.ZemaxSource!;
                }
                var result = source.BuildMixedSystem();
                var group = file.Value.GetProperty("firstGroup").GetInt32();
                var saved = Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".staropt");
                try
                {
                    foreach(var optic in result.Configurations)
                        if (!optic.SurfaceGroup.Items.Any(s=>s.Geometry is MixedGroupGeometry))
                            throw new NotSupportedException("No executable mixed group in sequential prescription.");
                    var faceCount = new Layout2DBuilder(result.ActiveOptic).Build3D(options:new(RayCount:0)).Surfaces
                        .Where(s=>s.IsPolygonGroup).Sum(s=>s.Faces.Count);
                    if (faceCount == 0) throw new InvalidDataException("3D layout contains no group faces.");
                    await StarOptProjectStore.SaveAsync(new(result.Configurations,result.ActiveConfigurationIndex, NonSequentialDocument: intake),saved);
                    var reopened = await StarOptProjectStore.LoadAsync(saved);
                    var portable = reopened.NonSequentialDocument!.ZemaxSource!.BuildMixedSystem();
                    if (reopened.NonSequentialDocument.ZemaxSource.Sha256 != source.Sha256) throw new InvalidDataException("Reopened prescription differs.");
                    static Layout3DPoint[] LayoutVertices(Optic optic) =>
                        new Layout2DBuilder(optic).Build3D(options: new(RayCount: 0)).Surfaces
                            .SelectMany(surface => surface.Faces).SelectMany(face => face.Points).ToArray();

                    for (int config = 0; config < result.Configurations.Count; config++)
                    {
                        var vertices = LayoutVertices(result.Configurations[config]);
                        if (!vertices.SequenceEqual(LayoutVertices(reopened.Configurations[config])) ||
                            !vertices.SequenceEqual(LayoutVertices(portable.Configurations[config])))
                            throw new InvalidDataException($"Reopened layout differs in configuration {config + 1}.");
                    }
                    var rays = new List<object>();
                    foreach(var row in file.Value.GetProperty("rows").EnumerateArray())
                    {
                        var config = row.GetProperty("config").GetInt32()-1;
                        var wave = row.GetProperty("wave").GetInt32()-1;
                        var launch = row.GetProperty("launch").EnumerateArray().Select(x=>x.GetDouble()).ToArray();
                        var stages = new List<object>();
                        Shot? Shoot(Optic optic, bool collect = false)
                        {
                            var tracer=optic.SequentialRayTracer;
                            var bundle=tracer.RayGenerator.GenerateGeneric(launch[0],launch[1],launch[2],launch[3],optic.Wavelengths[wave].Micrometers);
                            var trace=tracer.Trace(bundle);
                            var samples=trace.RayHistories.Single();
                            if (collect)
                            {
                                foreach (var sample in samples)
                                {
                                    var surface = optic.SurfaceGroup.Items[sample.SurfaceNumber];
                                    stages.Add(new { surface = result.SourceSurfaceNumbers[config][sample.SurfaceNumber],
                                        point = surface.CoordinateSystem.ToLocalPoint(sample.Position),
                                        direction = surface.CoordinateSystem.ToLocalDirection(sample.Direction),
                                        opl = sample.PhaseInclusiveOpticalPathLength ?? sample.CumulativeOpticalPathLength,
                                        glass = surface.MaterialAfter.Name,
                                        index = sample.RefractiveIndexAfter });
                                }
                            }
                            var last=samples.LastOrDefault();
                            if (last is null || last.Vignetted || last.SurfaceNumber!=optic.SurfaceGroup.Items.Count-1) return null;
                            var frame=optic.SurfaceGroup.Items[^1].CoordinateSystem;
                            var previous = group > 1 ? samples.First(s => s.SurfaceNumber == result.SourceSurfaceNumbers[config].ToList().IndexOf(group-1)) : null;
                            var start = previous?.PhaseInclusiveOpticalPathLength ?? previous?.CumulativeOpticalPathLength ?? 0;
                            if (group == 1 && optic.SurfaceGroup.Items[1].Geometry is NonSequentialGroupGeometry port && double.IsInfinity(optic.SurfaceGroup.Items[0].Thickness))
                            {
                                var ray = bundle.Rays[0];
                                var launchFrame = optic.SurfaceGroup.Items[1].CoordinateSystem;
                                var origin = port.Exit.ToGlobalPoint(launchFrame.ToLocalPoint(ray.Origin));
                                var direction = port.Exit.ToGlobalDirection(launchFrame.ToLocalDirection(ray.Direction));
                                // OPTH for an infinite object starts at the common incident wavefront through the entrance vertex.
                                start = -(origin.X * direction.X + origin.Y * direction.Y + origin.Z * direction.Z)
                                    * optic.SurfaceGroup.Items[0].MaterialAfter.RefractiveIndex(ray.WavelengthNanometers);
                            }
                            var physical = frame.ToLocalDirection(last.Direction);
                            var reported = NonSequentialGroupGeometry.SequentialDirection(optic.SurfaceGroup.Items, last.SurfaceNumber, physical);
                            return new(frame.ToLocalPoint(last.Position), physical, reported, (last.PhaseInclusiveOpticalPathLength ?? last.CumulativeOpticalPathLength)-start);
                        }
                        var first = Shoot(result.Configurations[config], captureStages);
                        var second = Shoot(reopened.Configurations[config]);
                        var rebuilt = Shoot(portable.Configurations[config]);
                        Vector3D V(string key){var a=row.GetProperty(key);return new(a[0].GetDouble(),a[1].GetDouble(),a[2].GetDouble());}
                        bool valid = row.TryGetProperty("xyz",out _);
                        rays.Add(new { config=config+1,wave=wave+1,launch,zemaxHit=valid,localHit=first!=null,reopenIdentical=first==second && first==rebuilt,
                            stages=captureStages ? stages : null, localPoint=first?.Point,localDirection=first?.Direction, reportedLmn=first?.ReportedDirection,localOplMm=first?.Path,
                            positionMm=first!=null&&valid?(double?)(first.Point-V("xyz")).Length:null,
                            direction=first!=null&&valid?(double?)(first.ReportedDirection-V("lmn")).Length:null,
                            segmentDirection=first!=null && row.TryGetProperty("incomingSegment",out var segment) && segment.ValueKind==JsonValueKind.Array
                                ? (double?)(first.Direction-V("incomingSegment")).Length:null,
                            oplMm=first!=null&&valid?(double?)Math.Abs(first.Path-row.GetProperty("oplMm").GetDouble()):null });
                    }
                    var bounds = new Dictionary<int,Dictionary<string,double[]>>();
                    for (int i=0;i<result.Configurations.Count;i++)
                    {
                        var objects=new Dictionary<string,double[]>();
                        var surfaces=result.Configurations[i].SurfaceGroup.Items;
                        for (int j=0;j<surfaces.Count;j++)
                        {
                            if (surfaces[j].Geometry is not MixedGroupGeometry mixed) continue;
                            foreach (var obj in mixed.Faces.GroupBy(f=>f.VolumeIndex))
                            {
                                var points=obj.SelectMany(f=>f.Vertices).Select(surfaces[j].CoordinateSystem.ToGlobalPoint)
                                    .Select(surfaces[^1].CoordinateSystem.ToLocalPoint).ToArray();
                                objects.Add($"{result.SourceSurfaceNumbers[i][j]}/{obj.Key+1}",
                                    [points.Min(p=>p.X),points.Min(p=>p.Y),points.Min(p=>p.Z),
                                     points.Max(p=>p.X),points.Max(p=>p.Y),points.Max(p=>p.Z)]);
                            }
                        }
                        bounds.Add(i+1,objects);
                    }
                    rows.Add(file.Name,new{faceCount,bounds,rays});
                }
                finally { if(File.Exists(saved))File.Delete(saved); }
            }
            catch(Exception ex){rows.Add(file.Name,new{error=ex.Message});}
        }
        await File.WriteAllTextAsync(output,JsonSerializer.Serialize(rows));
    }
    private sealed record Shot(Vector3D Point, Vector3D Direction, Vector3D ReportedDirection, double Path);
}

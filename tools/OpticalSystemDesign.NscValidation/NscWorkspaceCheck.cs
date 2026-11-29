using System.Globalization;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

internal static class NscWorkspaceCheck
{
    public static async Task Catalog(string catalog, string reference, string editedReference, string editedDirectory, string output)
    {
        using var zemax = JsonDocument.Parse(await File.ReadAllTextAsync(reference));
        using var zemaxEdited = JsonDocument.Parse(await File.ReadAllTextAsync(editedReference));
        var rows = new List<object>();
        using var scratch = new ScratchProject();
        foreach (var path in Directory.EnumerateFiles(catalog, "*", SearchOption.AllDirectories)
            .Where(p => Path.GetExtension(p).Equals(".zmx", StringComparison.OrdinalIgnoreCase)).Order())
        {
            var relative = Path.GetRelativePath(catalog, path).Replace('\\', '/');
            try
            {
                var imported = ZemaxNonSequentialReader.Read(path);
                var original = imported.OpenDocument();
                var objects = zemax.RootElement.GetProperty("files").GetProperty(relative).GetProperty("rows");
                if (objects.GetArrayLength() != imported.Objects.Count) throw new InvalidDataException("Zemax object count mismatch");
                var maxPoseError = 0d;
                var count = 0;
                // Compare the actual editor's independent (non-driven) pose cells.
                for (var i = 0; i < imported.Objects.Count; i++)
                {
                    var item = imported.Objects[i];
                    var pose = objects[i].GetProperty("pose");
                    var stored = item.Records.Single(r => r.Keyword == "NSOP");
                    var solve = item.Records.FirstOrDefault(r => r.Keyword == "NSOV");
                    for (var c = 0; c < 6; c++)
                    {
                        if (solve?.Values.ElementAtOrDefault(c) is not (null or "0" or "1")) continue;
                        var x = double.Parse(stored.Values[c], CultureInfo.InvariantCulture);
                        maxPoseError = Math.Max(maxPoseError, Math.Abs(x-pose[c].GetDouble()));
                        count++;
                    }
                }
                var scale = imported.Records.FirstOrDefault(r => r.Keyword == "UNIT")?.Values[0] switch
                { "METER" => 1000, "IN" => 25.4, "CM" => 10, _ => 1 };
                var (maxRotationError, maxOriginErrorMm) = CompareFrames(original, imported, objects, scale);
                var editImport = imported;
                int? editedObject = null, editedColumn = null;
                double? editedValue = null;
                var candidate = original;
                if (original.ZemaxSource is { } src)
                {
                    var cells = from o in imported.Objects from c in src.NumericCells(o.Number)
                                where !c.Driven && c.Column <= 3 select (o.Number, Cell:c);
                    var (number,cell) = cells.First();
                    editedObject = number; editedColumn = cell.Column; editedValue = cell.Value + 0.125;
                    var change = src.EditNumericCell(number,cell.Column,editedValue.Value);
                    editImport = change;
                    candidate = change.OpenDocument();
                    if (editedDirectory != "-")
                    {
                        var exported = Path.Combine(editedDirectory, relative);
                        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(exported))!);
                        await File.WriteAllBytesAsync(exported, change.OriginalBytes());
                    }
                }
                else
                {
                    candidate = original.Clone();
                    var first = imported.Objects.SelectMany(o =>
                        Enumerable.Range(0,3).Where(c => o.Records.FirstOrDefault(r => r.Keyword == "NSOV")?.Values[c]
                            is null or "0" or "1").Select(c => (o, c))).First();
                    var selected = candidate.FindObject(first.o.MappedObject!.Id);
                    var frame = selected.LocalCoordinateSystem;
                    var origin = frame.Origin;
                    editedObject = first.o.Number; editedColumn = first.c + 1;
                    editedValue = (first.c == 0 ? origin.X : first.c == 1 ? origin.Y : origin.Z) / scale + 0.125;
                    var millimeters = editedValue.Value * scale;
                    var shifted = first.c switch { 0 => origin with { X = millimeters }, 1 => origin with { Y = millimeters }, _ => origin with { Z = millimeters } };
                    candidate.Replace(selected.Id,selected with { LocalCoordinateSystem = frame with { Origin = shifted } });
                }
                await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:candidate),scratch.Path);
                var restored = (await StarOptProjectStore.LoadAsync(scratch.Path)).NonSequentialDocument!;
                if (NonSequentialSceneHasher.Compute(restored) != NonSequentialSceneHasher.Compute(candidate))
                    throw new InvalidDataException("Saved scene identity mismatch");
                if (restored.ZemaxSource is { } sourceAfter && editedObject is int numberEdited &&
                    sourceAfter.NumericCells(numberEdited).Single(c => c.Column == editedColumn).Value != editedValue)
                    throw new InvalidDataException("Restored edit differs");
                var editedRows = zemaxEdited.RootElement.GetProperty("files").GetProperty(relative).GetProperty("rows");
                double editError = Math.Abs(editedValue!.Value - editedRows[editedObject!.Value-1].GetProperty("pose")[editedColumn!.Value-1].GetDouble());
                var (editedRotationError, editedOriginErrorMm) = CompareFrames(restored,editImport,editedRows,scale);
                int? segments = null;
                if (restored.ZemaxSource is null)
                {
                    var point = restored.FindObject(imported.Objects[editedObject!.Value - 1].MappedObject!.Id).LocalCoordinateSystem.Origin;
                    if ((editedColumn == 1 ? point.X : editedColumn == 2 ? point.Y : point.Z) != editedValue * scale)
                        throw new InvalidDataException("Restored native edit differs");
                    var request = new NonSequentialDocumentTraceRequest(NonSequentialTracePurpose.Layout);
                    var before = new NonSequentialDocumentTracer().Trace(candidate,Optic.CreateBlank().Materials,request);
                    var after = new NonSequentialDocumentTracer().Trace(restored,Optic.CreateBlank().Materials,request);
                    if (!before.Branches.SelectMany(b => b.Segments).SequenceEqual(after.Branches.SelectMany(b => b.Segments)))
                        throw new InvalidDataException("Round-trip rays differ");
                    segments = after.SegmentCount;
                }
                rows.Add(new {file=relative, objects=imported.Objects.Count, geometryObjects=restored.Objects.Count,
                    native=restored.ZemaxSource is null, poseColumns=count, maxPoseError, maxRotationError, maxOriginErrorMm, editedObject, editedColumn, editedValue,
                    editError, editedRotationError, editedOriginErrorMm, roundTrip=true, layoutSegments=segments, blockers=imported.Diagnostics.Where(d=>d.Blocking).Select(d=>d.Code).Distinct().ToArray()});
            }
            catch (Exception ex) { rows.Add(new {file=relative, error=ex.Message}); }
        }
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(rows,new JsonSerializerOptions{WriteIndented=true}));
    }

    private static (double Rotation, double OriginMm) CompareFrames(NonSequentialDocument scene,
        ZemaxNscImportResult mapping, JsonElement rows, double scale)
    {
        double rotationError = 0, positionError = 0;
        var sourceById = mapping.Objects.Where(o => o.MappedObject != null).ToDictionary(o => o.MappedObject!.Id);
        foreach (var obj in scene.Objects)
        {
            var reference = rows[sourceById[obj.Id].Number-1].GetProperty("matrix");
            var ex = scene.ToWorldDirection(obj.Id,new(1,0,0));
            var ey = scene.ToWorldDirection(obj.Id,new(0,1,0));
            var ez = scene.ToWorldDirection(obj.Id,new(0,0,1));
            double[] rotation = [ex.X,ey.X,ez.X,ex.Y,ey.Y,ez.Y,ex.Z,ey.Z,ez.Z];
            for (int k=0;k<9;k++) rotationError=Math.Max(rotationError,Math.Abs(rotation[k]-reference[k].GetDouble()));
            var pos=scene.ToWorldPoint(obj.Id,new(0,0,0));
            double[] translation=[pos.X,pos.Y,pos.Z];
            for (int k=0;k<3;k++) positionError=Math.Max(positionError,Math.Abs(translation[k]-scale*reference[k+9].GetDouble()));
        }
        return (rotationError,positionError);
    }

    public static async Task Pure(string catalog, string reference, string output)
    {
        using var native = JsonDocument.Parse(await File.ReadAllTextAsync(reference));
        var rows = new List<object>();
        using var scratch = new ScratchProject();
        foreach (var file in native.RootElement.EnumerateObject())
        {
            var imported = ZemaxNonSequentialReader.Read(Path.Combine(catalog, file.Name));
            if (!imported.CanApply)
            {
                rows.Add(new { file = file.Name, executable = false, blockers = imported.Diagnostics.Where(p => p.Blocking)
                    .Select(p => new { p.Code, p.ObjectNumber, p.Message }).ToArray() });
                continue;
            }
            try
            {
                var document = imported.OpenDocument();
                var phases = new List<object>();
                foreach (var mode in new[] { "original", "reopenedEdit" })
                {
                    if (mode == "reopenedEdit")
                    {
                        var first = document.Objects.First();
                        var frame = first.LocalCoordinateSystem;
                        document.Replace(first.Id, first with { LocalCoordinateSystem = frame with { Origin = frame.Origin with { X = frame.Origin.X + .125 } } });
                    }
                    var faces = WorldFaces(document);
                    await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: document), scratch.Path);
                    var reopened = (await StarOptProjectStore.LoadAsync(scratch.Path)).NonSequentialDocument!;
                    if (NonSequentialSceneHasher.Compute(document) != NonSequentialSceneHasher.Compute(reopened) ||
                        JsonSerializer.Serialize(faces) != JsonSerializer.Serialize(WorldFaces(reopened)))
                        throw new InvalidDataException("Pure NSC scene or 3D vertices changed on reopen.");
                    double geometryError = 0;
                    int comparedObjects = 0;
                    foreach (var obj in file.Value.GetProperty(mode).EnumerateObject())
                    {
                        var number = int.Parse(obj.Name, CultureInfo.InvariantCulture);
                        var id = imported.Objects[number - 1].MappedObject!.Id;
                        var points = faces[id].SelectMany(f => f).ToArray();
                        if (points.Length == 0) throw new InvalidDataException("Native visible geometry is missing.");
                        var bounds = new[] { points.Min(p => p.X), points.Min(p => p.Y), points.Min(p => p.Z),
                            points.Max(p => p.X), points.Max(p => p.Y), points.Max(p => p.Z) };
                        var target = obj.Value;
                        for (int k = 0; k < 6; k++)
                            geometryError = Math.Max(geometryError, Math.Abs(bounds[k] - target[k / 3 + 1][k % 3].GetDouble()));
                        comparedObjects++;
                    }
                    var tracer = new NonSequentialDocumentTracer();
                    var request = new NonSequentialDocumentTraceRequest(NonSequentialTracePurpose.Layout);
                    var before = tracer.Trace(document, Optic.CreateBlank().Materials, request);
                    var after = tracer.Trace(reopened, Optic.CreateBlank().Materials, request);
                    if (JsonSerializer.Serialize(before) != JsonSerializer.Serialize(after))
                        throw new InvalidDataException("Pure NSC trace changed on reopen.");
                    phases.Add(new { mode, objects = document.Objects.Count, comparedObjects, geometryErrorMm = geometryError,
                        faces = faces.Values.Sum(v => v.Length), layoutSegments = before.SegmentCount, exactReopenSceneAndVertices = true, exactReopenTrace = true });
                    document = reopened;
                }
                rows.Add(new { file = file.Name, executable = true, phases });
            }
            catch (Exception ex) { rows.Add(new { file = file.Name, executable = imported.CanApply, error = ex.Message }); }
        }
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(rows, new JsonSerializerOptions { WriteIndented = true }));

        static Dictionary<Guid, OpticalSystemDesign.Core.Backend.Vector3D[][]> WorldFaces(NonSequentialDocument d) =>
            d.Objects.ToDictionary(o => o.Id, o => NonSequentialDisplayGeometry.LocalFaces(d, o)
                .Select(face => face.Select(point => d.ToWorldPoint(o.Id, point)).ToArray()).ToArray());
    }

    public static async Task Angular(string reference, string output)
    {
        using var data = JsonDocument.Parse(await File.ReadAllTextAsync(reference));
        var rows = new List<object>();
        foreach (var item in data.RootElement.EnumerateArray())
        {
            var input = Path.Combine(Path.GetDirectoryName(reference)!, item.GetProperty("file").GetString()!);
            var document = ZemaxNonSequentialReader.Read(input).OpenDocument();
            var result = new NonSequentialDocumentTracer().Trace(document, Optic.CreateBlank().Materials,
                new(OutputMode: NonSequentialTraceOutputMode.SummaryOnly));
            var frame = result.Detectors.Single();
            var angular = frame.AngularPowerByWavelength!.Values.Single();
            var actual = angular.Select((power, index) => (power, index)).Where(p => p.power != 0).ToArray();
            var target = item.GetProperty("flux").EnumerateArray().Select(p => p.GetDouble()).ToArray();
            var expected = target.Select((power, index) => (power, index)).Where(p => p.power != 0).ToArray();
            if (!actual.Select(p => p.index).SequenceEqual(expected.Select(p => p.index)))
                throw new InvalidDataException("Polar angular bin differs from reference.");
            var detector = (DetectorRectangleParameters)document.Objects.Single(p => p.Id == frame.DetectorId).Parameters;
            var solidAngle = actual.Sum(p => NonSequentialDetectorAngles.PixelSolidAngle(detector, p.index % detector.PixelsX, p.index / detector.PixelsX));
            rows.Add(new { file = Path.GetFileName(input), index = actual.Select(p => p.index), power = actual.Sum(p => p.power),
                intensity = actual.Sum(p => p.power) / solidAngle, referenceIntensity = expected.Sum(p => p.power), sameBins = true });
        }
        var full = new DetectorRectangleParameters(PixelsX: 64, PixelsY: 64);
        double hemisphere = 0;
        for (int y = 0; y < 64; y++)
            for (int x = 0; x < 64; x++) hemisphere += NonSequentialDetectorAngles.PixelSolidAngle(full, x, y);
        if (Math.Abs(hemisphere - 2 * Math.PI) > 1e-11) throw new InvalidDataException("Angular solid angle conservation failed.");
        await File.WriteAllTextAsync(output, JsonSerializer.Serialize(new { rows, hemisphere }, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static async Task Detector(string input,string reference,string output, bool edited = false)
    {
        var result = ZemaxNonSequentialReader.Read(input);
        if (!result.CanApply) throw new InvalidDataException(string.Join("\n",result.Diagnostics.Where(d=>d.Blocking).Select(d=>d.Message)));
        var document = result.Document!;
        if (edited)
        {
            var cell = result.Objects.SelectMany(o => Enumerable.Range(0, 3)
                .Where(c => o.Records.FirstOrDefault(r => r.Keyword == "NSOV")?.Values[c] is null or "0" or "1")
                .Select(c => (Object: o, Column: c))).First();
            var first = document.FindObject(cell.Object.MappedObject!.Id);
            var frame = first.LocalCoordinateSystem; var p = frame.Origin;
            var position = cell.Column switch { 0 => p with { X = p.X + .125 }, 1 => p with { Y = p.Y + .125 }, _ => p with { Z = p.Z + .125 } };
            document.Replace(first.Id, first with { LocalCoordinateSystem = frame with { Origin = position } });
        }
        using var scratch = new ScratchProject();
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:document),scratch.Path);
        var reopened = (await StarOptProjectStore.LoadAsync(scratch.Path)).NonSequentialDocument!;
        var request = new NonSequentialDocumentTraceRequest(OutputMode:NonSequentialTraceOutputMode.SummaryOnly);
        var tracer = new NonSequentialDocumentTracer();
        var simulated = tracer.Trace(document,Optic.CreateBlank().Materials,request);
        var replay = tracer.Trace(reopened,Optic.CreateBlank().Materials,request);
        using var zemax = JsonDocument.Parse(await File.ReadAllTextAsync(reference));
        if (zemax.RootElement.GetProperty("file").GetString() != Path.GetFileName(input))
            throw new InvalidDataException("Reference is for a different design");
        if (JsonSerializer.Serialize(simulated.EnergyBalance) != JsonSerializer.Serialize(replay.EnergyBalance))
            throw new InvalidDataException("Trace energy balance changed on reopen");
        var detectors = new List<object>();
        foreach (var detector in simulated.Detectors)
        {
            var number = document.Objects.ToList().FindIndex(o=>o.Id==detector.DetectorId)+1;
            var target = zemax.RootElement.GetProperty("detectors").GetProperty(number.ToString(CultureInfo.InvariantCulture));
            var native = target.GetProperty("flux").EnumerateArray().Select(p=>p.GetDouble()).ToArray();
            var shape = target.GetProperty("shape");
            if (shape[0].GetInt32()!=detector.PixelsY || shape[1].GetInt32()!=detector.PixelsX)
                throw new InvalidDataException("Detector grid dimensions differ");
            double[] Pixels(NonSequentialDetectorFrame frame) => Enumerable.Range(0,native.Length)
                .Select(i=>frame.PowerByWavelength.Values.Sum(w=>w[i])).ToArray();
            var values = Pixels(detector);
            var after = replay.Detectors.Single(d => d.DetectorId == detector.DetectorId);
            if (JsonSerializer.Serialize(detector) != JsonSerializer.Serialize(after))
                throw new InvalidDataException("Detector pixels changed on reopen");
            var power = result.Objects.Where(o => o.MappedObject?.Parameters is SourceParameters)
                .Sum(o => double.Parse(o.Records.Single(r=>r.Keyword=="NSOD" && r.Values[0]=="3").Values[1],CultureInfo.InvariantCulture));
            var hitCount = detector.HitCountByWavelength!.Values.Sum(b=>b.Sum());
            var referenceHits = target.GetProperty("hits").GetInt64();
            // Detector flux is normalized by the total launched source power in each solver's own units.
            var sourceFraction=simulated.EnergyBalance.SourcePowerWatts;
            var differences=values.Zip(native,(x,y)=>x/sourceFraction-y/power).ToArray();
            detectors.Add(new {number,detector.PixelsX,detector.PixelsY,hitCount,referenceHits,
                fraction=values.Sum()/sourceFraction,zemaxFraction=native.Sum()/power,
                maxAbsPixelFraction=differences.Max(Math.Abs),rmsPixelFraction=Math.Sqrt(differences.Average(x=>x*x)),
                pixelFractions=values.Select(x=>x/sourceFraction),
                roundTripPixelsIdentical=true, roundTripAllDetectorChannelsIdentical=true});
        }
        await File.WriteAllTextAsync(output,JsonSerializer.Serialize(new { file=Path.GetFileName(input),
            edited, rays=NonSequentialDocumentTracer.SourceRayCount(document,request),detectors},new JsonSerializerOptions{WriteIndented=true}));
    }

    private sealed class ScratchProject : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid()+".staropt");
        public void Dispose() => File.Delete(Path);
    }
}

using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.MicroOptics;

// A published snapshot only. The solver never consumes a saved measurement.
public sealed record NanoProject(NanoScene Scene, NanoSpectrumSample[] Spectrum,
    NanoFieldSlice? FiniteField = null, GratingSimulation? Grating = null);

public static partial class NanoSceneFile
{
    private const string ProjectFormat = "micro-optics-project-v1";
    private sealed record SavedResults(string SceneFormat, string SceneHash, NanoSpectrumSample[] Spectrum,
        NanoFieldSlice? FiniteField, GratingSimulation? Grating);

    private sealed class ComplexPair : JsonConverter<Complex>
    {
        public override Complex Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray || !reader.Read() || reader.TokenType != JsonTokenType.Number ||
                !reader.TryGetDouble(out double real) || !reader.Read() || reader.TokenType != JsonTokenType.Number ||
                !reader.TryGetDouble(out double imaginary) || !reader.Read() || reader.TokenType != JsonTokenType.EndArray ||
                !double.IsFinite(real) || !double.IsFinite(imaginary)) throw new JsonException();
            return new(real, imaginary);
        }

        public override void Write(Utf8JsonWriter writer, Complex value, JsonSerializerOptions options)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(value.Real);
            writer.WriteNumberValue(value.Imaginary);
            writer.WriteEndArray();
        }
    }

    // Lazy creation avoids relying on the order of partial class initializers.
    private static readonly Lazy<JsonSerializerOptions> ArchiveOptions = new(CreateArchiveOptions);
    private static JsonSerializerOptions CreateArchiveOptions() => new(Options)
    {
        WriteIndented = false, IgnoreReadOnlyProperties = true, RespectNullableAnnotations = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter<GratingScan>(allowIntegerValues: false) }
    };

    private static string SceneHash(NanoScene scene)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(scene, Options);
        if (bytes.Length > Limit) throw new InvalidDataException("微纳工程模型过大。");
        return Convert.ToHexString(SHA256.HashData(bytes));
    }

    public static Task SaveProjectAsync(string path, NanoProject project)
    {
        if (project.Spectrum.Length == 0 && project.FiniteField == null && project.Grating == null)
            return SaveAsync(path, project.Scene);
        return Task.Run(() =>
        {
            project.Scene.Validate();
            CheckResults(project);
            var data = new FileData(ProjectFormat, project.Scene)
            {
                Results = new(FormatFor(project.Scene), SceneHash(project.Scene), project.Spectrum,
                    project.FiniteField, project.Grating)
            };
            BoundedApplicationFile.WriteAtomic(path, BoundedApplicationFile.MaximumExportBytes,
                "Micro optics project", stream => JsonSerializer.Serialize(stream, data, ArchiveOptions.Value));
        });
    }

    public static Task<NanoProject> LoadProjectAsync(string path) => Task.Run(() =>
    {
        using var input = BoundedApplicationFile.OpenRead(path, BoundedApplicationFile.MaximumExportBytes, "Micro optics JSON");
        try
        {
            var data = JsonSerializer.Deserialize<FileData>(input, ArchiveOptions.Value);
            if (data is not { Scene: not null }) throw new JsonException();
            var scene = data.Scene;
            if (data.Results is { } r)
            {
                if (data.Format != ProjectFormat || FormatFor(scene) != r.SceneFormat ||
                    SceneHash(scene.Validate()) != r.SceneHash) throw new JsonException();
                var project = new NanoProject(scene, r.Spectrum, r.FiniteField, r.Grating);
                CheckResults(project);
                return project;
            }
            bool legacy = data.Format is "micro-optics-scene-v3" or "micro-optics-scene-v2" or "micro-optics-scene-v1";
            if (input.Length > SceneLimit(data.Format) || FormatFor(scene) != (legacy ? StandardFormat : data.Format)) throw new JsonException();
            return new NanoProject((legacy ? scene with { AutoMesh = false } : scene).Validate(), []);
        }
        catch (JsonException e) { throw new InvalidDataException("微纳工程文件无效或版本不受支持。", e); }
    });

    private static void CheckResults(NanoProject project)
    {
        const string invalid = "保存的仿真结果与工程设置不匹配。";
        var scene = project.Scene;
        var spectrum = project.Spectrum;
        if (project.Grating is { } grating)
        {
            grating.Design.Validate();
            if (grating.Orders.Count != 2 * grating.Design.OrderLimit + 1 || grating.Sweep.Count != grating.Design.Samples ||
                grating.Sweep.Any(o => o == null || !Enum.IsDefined(o.State) || !Enum.IsDefined(o.Limit)) ||
                grating.Sweep.Any(o => o.Order != grating.Design.Order) ||
                grating.Orders.Where((o, i) => o == null || o.Order != i - grating.Design.OrderLimit ||
                    !Enum.IsDefined(o.State) || !Enum.IsDefined(o.Limit)).Any())
                throw new InvalidDataException(invalid);
        }
        if (spectrum.Length == 0 && project.FiniteField == null) return;
        if ((scene.Finite != null) != (project.FiniteField != null) || scene.Finite != null && spectrum.Length > 0)
            throw new InvalidDataException(invalid);
        var monitors = scene.Solver == NanoSolver.Fdtd ? scene.Monitors.ToArray() : [];
        var seen = new HashSet<int>();
        static bool ValidEigen(NanoEigenSearch? search, NanoEigenEstimate? result)
        {
            if (search == null || result == null) return search == null && result == null;
            return result.Steps >= 1 && result.Steps <= search.MaximumSteps &&
                Complex.IsFinite(result.Frequency) && double.IsFinite(result.LastChange) && result.LastChange >= 0 &&
                result.Converged == (result.LastChange <= search.Tolerance * result.Frequency.Magnitude) &&
                (result.Converged || result.Steps == search.MaximumSteps);
        }

        void CheckMaps(NanoFieldSlice head, double? wavelength)
        {
            foreach (var f in head.AllFields())
            {
                if (f == null || !ReferenceEquals(f, head) && f.AdditionalFields.Count != 0 || !seen.Add(f.MonitorIndex) ||
                    (uint)f.MonitorIndex >= monitors.Length || f.Monitor != monitors[f.MonitorIndex] ||
                    wavelength.HasValue && Math.Abs(f.Monitor.WavelengthNm - wavelength.Value) > 1e-9 ||
                    !f.IsFrequencyDomain || f.Width <= 0 || f.Height <= 0 || (long)f.Width * f.Height != f.Values.Count ||
                    f.Values.Count > 800000 || f.Dielectric?.Permittivity.Count != f.Values.Count ||
                    f.Step <= 0 || !(f.DuNm > 0 && f.DvNm > 0) || !double.IsFinite(f.TimeFs + f.LeftNm + f.BottomNm + f.DuNm + f.DvNm) ||
                    f.DipoleAxis != scene.Finite?.Dipole.Axis || f.Source != scene.Finite?.Source ||
                    (f.FieldMesh != null) != (scene.Finite?.VerifyMesh == true) || f.Trace?.Probe != f.Monitor.Probe)
                    throw new InvalidDataException(invalid);
                if (scene.Finite?.SolveCw is { } cw
                    ? f.ContinuousWave is not { } loop || loop.Iterations != f.Step || f.Step >= cw.MaximumIterations ||
                        !(loop.RelativeResidual >= 0 && loop.RelativeResidual <= cw.Tolerance) || f.TimeFs != 0 ||
                        !ValidEigen(cw.EigenSearch, loop.Eigen) || loop != head.ContinuousWave || f.Dielectric.UsesLorentzPoles
                    : f.ContinuousWave != null) throw new InvalidDataException(invalid);
                if (scene.Finite is { AdditionalSources: not null } d
                    ? f.Excitations == null || !d.Sources(scene).SequenceEqual(f.Excitations)
                    : f.Excitations != null) throw new InvalidDataException(invalid);
                if (f.FieldMesh is { } mesh && (mesh.CoarseValues.Count != f.Values.Count ||
                    mesh.CoarseNm != scene.MeshStep || mesh.FineNm != scene.MeshStep / 2 ||
                    !double.IsFinite(mesh.Difference + mesh.Scale) || mesh.Difference < 0 || mesh.Scale < 0))
                    throw new InvalidDataException(invalid);
                if (f.Trace is { } t && ((t.Probe.Resonance != null) != (t.Resonances != null) ||
                    t.Resonances is { Length: > 10 } || t.Resonances?.Any(m => m == null ||
                        !(m.Frequency > 0 && m.Error >= 0) || !double.IsFinite(m.Frequency + m.ImaginaryFrequency + m.Error)) == true ||
                    t.Samples.Count != f.Step + 1 || !(t.DtFs > 0) ||
                    t.Windows.Any(w => w.Step <= 0 || w.Step > f.Step))) throw new InvalidDataException(invalid);
            }
        }
        if (project.FiniteField is { } field)
        {
            CheckMaps(field, null);
            if (scene.Finite?.Radiation != field.Radiation?.Monitor || field.AdditionalFields.Any(x => x.Radiation != null))
                throw new InvalidDataException(invalid);
            if (field.Radiation is { } r)
            {
                if (r.FarField is not { Length: 6 } || r.Monitor.Ldos != r.Ldos.HasValue ||
                    (r.Energy == null) != (r.Monitor.EnergyVolume == null) ||
                    r.Energy != null && !double.IsFinite(r.Energy.Total) ||
                    (r.Monitor.Decompose ? r.Modes is not [{ Polarization: NanoFieldComponent.Ex, GroupVelocity: 1 },
                        { Polarization: NanoFieldComponent.Ey, GroupVelocity: 1 }] : r.Modes != null) ||
                    !double.IsFinite(r.Flux + r.ForceX + r.ForceY + r.ForceZ + (r.Ldos ?? 0)))
                    throw new InvalidDataException(invalid);
                NanoFiniteSolver.Plan(scene);
            }
        }
        else
        {
            var band = scene.Solver == NanoSolver.Fdtd ? scene.BlochBand : null;
            int count = scene.Precision?.Count ?? (band == null ? NanoSpectrumSolver.Count : band.LastNm - band.FirstNm + 1);
            if (spectrum.Length != count) throw new InvalidDataException(invalid);
            for (int i = 0; i < count; i++)
            {
                var p = spectrum[i];
                double nm = scene.Precision?.At(i) ?? (band?.FirstNm ?? NanoSpectrumSolver.FirstNm) + i;
                if (p == null || p.Wavelength != nm || p.Resolved && (!double.IsFinite(p.Transmission + p.Reflection) ||
                    p.Cutoff != null || p.MeshReview is { Consistent: false } || p.BlochReview is { P.Stable: false } or { S.Stable: false }))
                    throw new InvalidDataException(invalid);
                if (p.Field != null) CheckMaps(p.Field, nm);
            }
        }
        if (seen.Count != monitors.Length) throw new InvalidDataException(invalid);
    }
}

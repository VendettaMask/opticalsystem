using System.Text;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.MicroOptics;

public enum NanoFdtdTable { Spectrum, Orders, Diagnostics, Field, Trace }

// Export the published snapshot. In particular, never re-solve or use a
// rejected pulse as the source of a spectrum or a diffraction order.
public static class NanoFdtdCsv
{
    public static bool Available(NanoFdtdTable table, IReadOnlyList<NanoSpectrumSample> samples) => table switch
    {
        NanoFdtdTable.Spectrum or NanoFdtdTable.Orders or NanoFdtdTable.Diagnostics => samples.Count != 0,
        NanoFdtdTable.Field => samples.Any(x => x.Field is { IsFrequencyDomain: true }),
        NanoFdtdTable.Trace => samples.Any(x => x.Field is { IsFrequencyDomain: true, Trace: not null }),
        _ => false
    };

    public static Task ExportAsync(string path, NanoFdtdTable table, IReadOnlyList<NanoSpectrumSample> samples,
        CancellationToken token = default)
    {
        if (!Available(table, samples)) throw new InvalidDataException("没有可导出的 FDTD 数据。");
        return Save(path, table, samples.ToArray(), null, token);
    }

    public static bool Available(NanoFdtdTable table, NanoFieldSlice field) =>
        field is { DipoleAxis: not null, IsFrequencyDomain: true } &&
        (table == NanoFdtdTable.Field || table == NanoFdtdTable.Trace && field.Trace != null);

    public static Task ExportAsync(string path, NanoFdtdTable table, NanoFieldSlice field, CancellationToken token = default)
    {
        if (!Available(table, field)) throw new InvalidDataException("没有可导出的 FDTD 数据。");
        return Save(path, table, [], field, token);
    }

    private static Task Save(string path, NanoFdtdTable table, NanoSpectrumSample[] snapshot, NanoFieldSlice? finite,
        CancellationToken token)
    {
        return Task.Run(() => BoundedApplicationFile.WriteAtomic(path, BoundedApplicationFile.MaximumExportBytes,
            "FDTD CSV", stream =>
            {
                using var writer = new StreamWriter(stream, new UTF8Encoding(false), 65536, leaveOpen: true);
                Write(writer, table, snapshot, finite, token);
                token.ThrowIfCancellationRequested();
            }), token);
    }

    private static string Status(NanoSpectrumSample p)
    {
        if (p.Resolved) return "passed";
        if (p.Cutoff != null || p.MeshReview?.NearCutoff == true) return "cutoff";
        return p.MeshReview is { TimeStable: true } ? "mesh_failed" : "time_failed";
    }

    private static void Write(TextWriter output, NanoFdtdTable table, NanoSpectrumSample[] samples, NanoFieldSlice? finite, CancellationToken token)
    {
        const string common = "wavelength_nm,power_check,mesh_checked";
        string columns = table switch
        {
            NanoFdtdTable.Spectrum => "T,R,one_minus_T_R,p_T,p_R,s_T,s_R,detected_T,detected_R,shared_by_symmetry",
            NanoFdtdTable.Orders => "m,n,polar_deg,azimuth_deg,T,R,in_transmission_cone,in_reflection_cone",
            NanoFdtdTable.Diagnostics => "grid,step_nm,mesh_power_change,time_passed,raw_T,raw_R,raw_one_minus_T_R," +
                "raw_p_T,raw_p_R,raw_s_T,raw_s_R,p_issues,s_issues,p_field_change,s_field_change," +
                "p_incident_mismatch,s_incident_mismatch,p_steps,s_steps,shared_by_symmetry",
            NanoFdtdTable.Field => "component,polarization,plane,x_nm,y_nm,z_nm,step,time_fs,raw_dft_real,raw_dft_imag,grid_n,grid_k",
            NanoFdtdTable.Trace => "component,polarization,x_nm,y_nm,z_nm,step,sample_fs,raw_real,raw_imag," +
                "window_end_fs,window_peak_squared,maximum_squared,decay_ratio",
            _ => throw new ArgumentOutOfRangeException(nameof(table))
        };
        if (finite != null)
        {
            output.WriteLine("wavelength_nm," + columns.Replace("polarization", "dipole_axis"));
            WriteMonitor(output, table, finite, FormattableString.Invariant($"{finite.Monitor.WavelengthNm:R}"), token);
            return;
        }
        output.WriteLine(common + "," + columns);
        string blank = new(',', columns.Count(c => c == ',') + 1);
        foreach (var p in samples)
        {
            token.ThrowIfCancellationRequested();
            var mesh = p.MeshReview;
            var prefix = FormattableString.Invariant($"{p.Wavelength:R},{Status(p)},{mesh != null}");
            void Row(FormattableString data)
            {
                output.Write(prefix);
                output.WriteLine(FormattableString.Invariant(data));
            }
            if (!p.Resolved && table is NanoFdtdTable.Spectrum or NanoFdtdTable.Orders)
            {
                output.WriteLine(prefix + blank);
                continue;
            }
            switch (table)
            {
                case NanoFdtdTable.Spectrum:
                    var pol = p.Polarized;
                    Row($",{p.Transmission:R},{p.Reflection:R},{p.PowerBalance:R},{pol?.PT:R},{pol?.PR:R},{pol?.ST:R},{pol?.SR:R},{p.DetectedTransmission:R},{p.DetectedReflection:R},{pol?.SharedBySymmetry}");
                    break;
                case NanoFdtdTable.Orders:
                    foreach (var o in p.Orders)
                        Row($",{o.M},{o.N},{o.Direction.PolarDegrees:R},{o.Direction.AzimuthDegrees:R},{o.Transmission:R},{o.Reflection:R},{o.InTransmissionCone},{o.InReflectionCone}");
                    break;
                case NanoFdtdTable.Diagnostics:
                    if (mesh == null) Diagnostic("single", null, p.OriginalSample());
                    else
                    {
                        Diagnostic("coarse", mesh.CoarseStepNm, mesh.Coarse);
                        Diagnostic("fine", mesh.FineStepNm, mesh.Fine);
                    }
                    break;
                case NanoFdtdTable.Field or NanoFdtdTable.Trace when p.Field is { IsFrequencyDomain: true } field:
                    WriteMonitor(output, table, field, prefix, token);
                    break;
            }

            void Diagnostic(string grid, double? step, NanoSpectrumSample raw)
            {
                var a = raw.Polarized;
                var b = raw.BlochReview;
                // Flags can contain comma-separated names. Keep each set in one column.
                static string Flags(NanoBlochWindow? w) => w?.Issues.ToString().Replace(", ", "|") ?? "";
                Row($",{grid},{step:R},{mesh?.MaximumPowerChange:R},{raw.Resolved},{raw.Transmission:R},{raw.Reflection:R},{raw.PowerBalance:R},{a?.PT:R},{a?.PR:R},{a?.ST:R},{a?.SR:R},{Flags(b?.P)},{Flags(b?.S)},{b?.P.FieldChange:R},{b?.S.FieldChange:R},{b?.P.IncidentMismatch:R},{b?.S.IncidentMismatch:R},{b?.P.Steps},{b?.S.Steps},{a?.SharedBySymmetry}");
            }
        }
    }

    private static void WriteMonitor(TextWriter output, NanoFdtdTable table, NanoFieldSlice f, string prefix, CancellationToken token)
    {
        string source = f.DipoleAxis?.ToString() ?? (f.Monitor.IsS ? "s" : "p");
        void Row(FormattableString data)
        {
            output.Write(prefix);
            output.WriteLine(FormattableString.Invariant(data));
        }
        switch (table)
        {
            case NanoFdtdTable.Field:
                var m = f.Monitor;
                prefix += $",{m.Component},{source},{m.Plane}";
                for (int i = 0; i < f.Values.Count; i++)
                {
                    if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                    double u = f.LeftNm + i % f.Width * f.DuNm, v = f.BottomNm + i / f.Width * f.DvNm;
                    double x = m.Plane == NanoFieldPlane.YZ ? m.OffsetNm : u;
                    double y = m.Plane == NanoFieldPlane.XZ ? m.OffsetNm : m.Plane == NanoFieldPlane.YZ ? u : v;
                    double z = m.Plane == NanoFieldPlane.XY ? m.OffsetNm : v;
                    var a = f.Values[i];
                    var n = f.Dielectric?.IndexAt(i);
                    double? k = f.Dielectric?.UsesLorentzPoles == true ? n?.Imaginary : null;
                    Row($",{x:R},{y:R},{z:R},{f.Step},{f.TimeFs:R},{a.Real:R},{a.Imaginary:R},{n?.Real:R},{k:R}");
                }
                break;
            case NanoFdtdTable.Trace when f.Trace is { } t:
                var probe = t.Probe;
                prefix += FormattableString.Invariant($",{f.Monitor.Component},{source},{probe.XNm:R},{probe.YNm:R},{probe.ZNm:R}");
                int window = 0;
                for (int i = 0; i < t.Samples.Count; i++)
                {
                    if ((i & 1023) == 0) token.ThrowIfCancellationRequested();
                    var a = t.Samples[i];
                    NanoDecayWindow? w = window < t.Windows.Count && t.Windows[window].Step == i ? t.Windows[window++] : null;
                    Row($",{i},{t.SampleTimeFs(i):R},{a.Real:R},{a.Imaginary:R},{w?.TimeFs:R},{w?.PeakSquared:R},{w?.MaximumSquared:R},{w?.Ratio:R}");
                }
                break;
        }
    }
}

using System.Text;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.MicroOptics;

public enum NanoFdtdTable { Spectrum, Orders, Diagnostics, Field, Trace, Resonances }

// Export the published snapshot. In particular, never re-solve or use a
// rejected pulse as the source of a spectrum or a diffraction order.
public static class NanoFdtdCsv
{
    public static bool Available(NanoFdtdTable table, IReadOnlyList<NanoSpectrumSample> samples) => table switch
    {
        NanoFdtdTable.Spectrum or NanoFdtdTable.Orders or NanoFdtdTable.Diagnostics => samples.Count != 0,
        NanoFdtdTable.Field => samples.Any(x => x.Field is { IsFrequencyDomain: true }),
        NanoFdtdTable.Resonances => samples.Any(x => x.Field?.AllFields().Any(f => f.Trace?.Resonances != null) == true),
        NanoFdtdTable.Trace => samples.Any(x => x.Field?.AllFields().Any(f => f.IsFrequencyDomain && f.Trace != null) == true),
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
        (table == NanoFdtdTable.Field || table == NanoFdtdTable.Trace && field.AllFields().Any(f => f.Trace != null)
            || table == NanoFdtdTable.Diagnostics && field.Radiation != null
            || table == NanoFdtdTable.Resonances && field.AllFields().Any(f => f.Trace?.Resonances != null));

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
        if (table == NanoFdtdTable.Resonances)
        {
            output.WriteLine("monitor_id,component,start_fs,min_nm,max_nm,frequency_inv_um,imag_frequency_inv_um,wavelength_nm,Q,amplitude_real,amplitude_imag,error");
            var maps = finite?.AllFields() ?? samples.SelectMany(s => s.Field?.AllFields() ?? []);
            foreach (var map in maps)
            {
                token.ThrowIfCancellationRequested();
                if (map.Trace?.Probe.Resonance is not { } band || map.Trace.Resonances is not { } modes) continue;
                foreach (var m in modes)
                    output.WriteLine(FormattableString.Invariant($"{map.MonitorIndex+1},{map.Monitor.Component},{band.FromFs:R},{band.MinNm:R},{band.MaxNm:R},{m.Frequency:R},{m.ImaginaryFrequency:R},{1000/m.Frequency:R},{m.Q:R},{m.Amplitude.Real:R},{m.Amplitude.Imaginary:R},{m.Error:R}"));
            }
            return;
        }
        if (table == NanoFdtdTable.Diagnostics && finite?.Radiation is { } r)
        {
            var p = r.Monitor;
            output.WriteLine("wavelength_nm,plane,x_nm,y_nm,z_nm,width_nm,height_nm,target_x_nm,target_y_nm,target_z_nm," +
                "flux,Fx,Fy,Fz,LDOS,Ex_re,Ex_im,Ey_re,Ey_im,Ez_re,Ez_im,Hx_re,Hx_im,Hy_re,Hy_im,Hz_re,Hz_im,F_re,F_im,J_re,J_im" +
                (r.Modes == null ? "" : ",Ex_plus_re,Ex_plus_im,Ex_minus_re,Ex_minus_im,Ex_vg,Ey_plus_re,Ey_plus_im,Ey_minus_re,Ey_minus_im,Ey_vg") +
                (r.Energy == null ? "" : ",energy_x_nm,energy_y_nm,energy_z_nm,size_x_nm,size_y_nm,size_z_nm,Ue,Um,U") +
                (p.CenteredFlux ? ",flux_grid" : ""));
            output.Write(FormattableString.Invariant($"{p.Wavelength:R},{p.Plane},{p.X:R},{p.Y:R},{p.Z:R},{p.Width:R},{p.Height:R},{p.TargetX:R},{p.TargetY:R},{p.TargetZ:R}"));
            output.Write(FormattableString.Invariant($",{r.Flux:R},{r.ForceX:R},{r.ForceY:R},{r.ForceZ:R},{r.Ldos:R}"));
            foreach (var v in r.FarField) output.Write(FormattableString.Invariant($",{v.Real:R},{v.Imaginary:R}"));
            output.Write(r.Ldos == null ? ",,,," : FormattableString.Invariant($",{r.F.Real:R},{r.F.Imaginary:R},{r.J.Real:R},{r.J.Imaginary:R}"));
            if (r.Modes != null)
                foreach (var mode in r.Modes)
                    output.Write(FormattableString.Invariant($",{mode.Forward.Real:R},{mode.Forward.Imaginary:R},{mode.Backward.Real:R},{mode.Backward.Imaginary:R},{mode.GroupVelocity:R}"));
            if (r.Energy is { } energy && p.EnergyVolume is { } region)
            {
                var x = region.CenterNm;
                var d = region.SizeNm;
                output.Write(FormattableString.Invariant($",{x.X:R},{x.Y:R},{x.Z:R},{d.X:R},{d.Y:R},{d.Z:R},{energy.Electric:R},{energy.Magnetic:R},{energy.Total:R}"));
            }
            if (p.CenteredFlux) output.Write(",centered");
            output.WriteLine();
            return;
        }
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
            if (finite.ContinuousWave != null)
                columns = columns.Replace("step,time_fs,raw_dft_real,raw_dft_imag", "iterations,relative_residual,cw_real,cw_imag");
            if (finite.ContinuousWave?.Eigen != null && table == NanoFdtdTable.Field)
                columns += ",eigen_real_per_um,eigen_imag_per_um,eigen_steps,eigen_change_per_um,eigen_converged";
            if (finite.AdditionalFields.Count > 0) columns = "monitor_id," + columns;
            if (finite.Excitations != null) columns += ",sources";
            else if (finite.Source != null)
                columns += ",size_x_nm,size_y_nm,size_z_nm,amplitude,waveform,end_fs,ramp_fs";
            if (finite.FieldMesh != null && table == NanoFdtdTable.Field)
                columns += ",coarse_nm,fine_nm,coarse_real,coarse_imag,max_absolute_difference,relative_difference,field_mesh_passed";
            output.WriteLine("wavelength_nm," + columns.Replace("polarization", "dipole_axis"));
            foreach (var map in finite.AllFields())
            {
                string key = FormattableString.Invariant($"{map.Monitor.WavelengthNm:R}");
                if (finite.AdditionalFields.Count > 0) key += $",{map.MonitorIndex + 1}";
                WriteMonitor(output, table, map, key, token);
            }
            return;
        }
        bool multi = table is NanoFdtdTable.Field or NanoFdtdTable.Trace &&
            samples.Any(p => p.Field is { AdditionalFields.Count: > 0 } or { MonitorIndex: > 0 });
        if (multi) columns = "monitor_id," + columns;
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
                    foreach (var map in field.AllFields())
                        WriteMonitor(output, table, map, multi ? $"{prefix},{map.MonitorIndex + 1}" : prefix, token);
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
        string source = f.Source?.Beam != null ? "beam" : f.DipoleAxis?.ToString() ?? (f.Monitor.IsS ? "s" : "p");
        string profile = f.Source is { } src
            ? FormattableString.Invariant($",{src.SizeXNm:R},{src.SizeYNm:R},{src.SizeZNm:R},{src.Amplitude:R},{(src.Current != null ? "custom" : src.EndFs == null ? "gaussian" : "continuous")},{src.EndFs:R},{src.RampFs:R}") : "";
        if (f.Excitations is { } sources)
        {
            source = "multi";
            profile = "," + string.Join('|', sources.Select(s =>
            {
                var p = s.Profile ?? new();
                return FormattableString.Invariant($"{s.Dipole.Axis}:{s.Dipole.XNm:R}:{s.Dipole.YNm:R}:{s.Dipole.ZNm:R}:{p.SizeXNm:R}:{p.SizeYNm:R}:{p.SizeZNm:R}:{p.Amplitude:R}:{s.WavelengthNm:R}:{s.GaussianWidthFs:R}:{p.EndFs:R}:{p.RampFs:R}");
            }));
        }
        if (f.ContinuousWave?.Eigen is { } eigen && table == NanoFdtdTable.Field)
            profile = FormattableString.Invariant($",{eigen.Frequency.Real:R},{eigen.Frequency.Imaginary:R},{eigen.Steps},{eigen.LastChange:R},{eigen.Converged}") + profile;
        void Row(FormattableString data, int pixel = -1)
        {
            output.Write(prefix);
            output.Write(FormattableString.Invariant(data));
            output.Write(profile);
            if (pixel >= 0 && f.FieldMesh is { } mesh)
            {
                var c = mesh.CoarseValues[pixel];
                output.Write(FormattableString.Invariant($",{mesh.CoarseNm:R},{mesh.FineNm:R},{c.Real:R},{c.Imaginary:R},{mesh.Difference:R},{mesh.RelativeDifference:R},{mesh.Passed}"));
            }
            output.WriteLine();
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
                    var (x, y, z) = m.Point(u, v);
                    var a = f.Values[i];
                    var n = f.Dielectric?.IndexAt(i);
                    double? k = f.Dielectric?.UsesLorentzPoles == true ? n?.Imaginary : null;
                    double timeOrResidual = f.ContinuousWave?.RelativeResidual ?? f.TimeFs;
                    Row($",{x:R},{y:R},{z:R},{f.Step},{timeOrResidual:R},{a.Real:R},{a.Imaginary:R},{n?.Real:R},{k:R}", i);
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

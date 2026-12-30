// Ported from NanoComp/meep v1.25.0 (GPL-2.0-or-later).
// Copyright (C) 2005-2022 Massachusetts Institute of Technology.
// See third_party/meep/README.md for source correspondence.
using System.Numerics;

namespace OpticalSystemDesign.MicroOptics;

public sealed record NanoTimeProbe(double XNm, double YNm, double ZNm, double WindowFs = 10)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoResonanceBand? Resonance { get; init; }
    internal void Validate()
    {
        if (Resonance is { } b && !(b.FromFs >= 0 && b.FromFs < 1e9 &&
            b.MinNm >= 450 && b.MinNm < b.MaxNm && b.MaxNm <= 750))
            throw new InvalidDataException("请检查共振分析起始时间和波长范围。");
        if (!double.IsFinite(XNm) || !double.IsFinite(YNm) || !double.IsFinite(ZNm) ||
            !double.IsFinite(WindowFs) || WindowFs <= 0)
            throw new InvalidDataException("请检查时域探针坐标，衰减窗口须为正数。");
    }
}

public sealed record NanoResonanceBand(double FromFs, double MinNm, double MaxNm);

public readonly record struct NanoDecayWindow(int Step, double TimeFs, double PeakSquared, double MaximumSquared)
{
    public double? Ratio => MaximumSquared > 0 ? PeakSquared / MaximumSquared : null;
}

// The sample index is the Meep step number, including the initial zero field.
// The decay clock is meep-time. The physical H sample is half a dt earlier.
public sealed record NanoTimeTrace(NanoTimeProbe Probe, double DtFs, double Shift,
    IReadOnlyList<Complex> Samples, IReadOnlyList<NanoDecayWindow> Windows)
{
    public double SampleTimeFs(int step) => (step - Shift) * DtFs;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoResonance[]? Resonances { get; init; }
}

internal sealed partial class NanoFdtd
{
    // scheme/meep.scm.in: run-until, get-field-point, stop-when-fields-decayed.
    // Retain all complete decay windows without changing the stop condition
    // of the power calculation. Neither preview cadence nor pause affects this.
    private sealed class PointRecorder(NanoTimeProbe probe, Grid grid, double shift, FieldTap[] taps,
        Func<int, Complex> read, CancellationToken token)
    {
        private readonly List<Complex> _samples = new(grid.Mesh.Steps + 1);
        private readonly List<NanoDecayWindow> _windows = [];
        private readonly double _window = probe.WindowFs * (299.792458 / 1000);
        private double _start, _peak, _maximum;

        internal void Record(int step)
        {
            Complex value = default;
            foreach (var tap in taps) value += tap.Weight * read(tap.Index);
            double magnitude = value.Magnitude;
            double squared = magnitude * magnitude;
            if (!double.IsFinite(squared))
                throw new ArithmeticException("场监视器出现非有限值，请检查网格和材料。");
            _samples.Add(value);
            if (step == 0) _maximum = squared;
            _peak = Math.Max(_peak, squared);
            // meep.hpp fields::round_time narrows to float in Meep units.
            double now = (float)(step * (grid.Dt / 1000));
            if (now <= _start + _window) return;
            _start = now;
            _maximum = Math.Max(_maximum, _peak);
            _windows.Add(new(step, step * grid.Dt / 299.792458, _peak, _maximum));
            _peak = 0;
        }

        internal NanoTimeTrace Finish()
        {
            var trace = new NanoTimeTrace(probe, grid.Dt / 299.792458, shift, _samples.AsReadOnly(), _windows.AsReadOnly());
            if (probe.Resonance is not { } band) return trace;
            double first = Math.Ceiling(band.FromFs / trace.DtFs + shift);
            if (first > _samples.Count - 6)
                throw new InvalidDataException("共振分析起始时间过晚，请保留至少 6 个样本。");
            return trace with { Resonances = NanoHarminv.Analyze(_samples.Skip((int)first).ToArray(),
                grid.Dt / 1000, 1000 / band.MaxNm, 1000 / band.MinNm, token: token) };
        }
    }
}

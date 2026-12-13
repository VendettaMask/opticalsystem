namespace OpticalSystemDesign.Core.NonSequential;

internal static class NonSequentialFieldBudget
{
    internal static bool RequiresPolarizedMirroring66(NonSequentialDocument? document) =>
        document?.TraceSettings.UsePolarization == true && document.Objects.Any(o =>
            o.Parameters is DetectorRectangleParameters { Mirroring: not NonSequentialDetectorMirroring.None });

    internal static void Validate(NonSequentialDocument document)
    {
        if (document.Objects.Any(o => o.Enabled && o.Parameters is DetectorRectangleParameters d
            && d.Mirroring != NonSequentialDetectorMirroring.None
            && (document.TraceSettings.CoherentDetection || d.PsfWavelengthNumber > 0)))
            throw new NotSupportedException("探测器镜像支持非相干偏振数据，尚不支持相干复场或 PSF 镜像。");
        foreach (var source in document.Objects.Select(o => o.Parameters).OfType<SourceParameters>())
        {
            if (source.Physics is not { } p) continue;
            foreach (var wavelength in SourceWavelengths(document, source))
                NonSequentialTemporalCoherence.Validate(p.CoherenceLengthMillimeters, wavelength);
            var polarization = p.EffectivePolarization;
            // Unused imported Jones amplitudes may both be zero. Preserve them,
            // and require a nonzero field as soon as polarized/coherent tracing is enabled.
            if (!document.TraceSettings.UsePolarization && !document.TraceSettings.CoherentDetection &&
                polarization is { Jx: 0, Jy: 0 })
                polarization = polarization with { Jx = 1 };
            polarization?.Validate();
            if (!double.IsFinite(p.PhaseDegrees) || p.CoherenceGroup is { Length: > 128 }
                || p.CoherenceGroup is not null && string.IsNullOrWhiteSpace(p.CoherenceGroup) || p.CoherenceGroup?.Any(char.IsControl) == true)
                throw new ArgumentException("光源需要有限初相位和有效相干组标识（至多 128 字符）。");
        }
        if (!document.TraceSettings.UsePolarization && !document.TraceSettings.CoherentDetection && !HasPsf(document)) return;
        var values = NumericSlots(document);
        if (values > NonSequentialDocument.MaximumDetectorPixelWavelengths
            && !(document.TraceSettings.UsePolarization && !document.TraceSettings.CoherentDetection && !HasPsf(document)
                && (ScalarSlots(document) <= NonSequentialDocument.MaximumDetectorPixelWavelengths || CanUseSparseDetector(document))))
            throw new InvalidOperationException($"偏振/相干探测器状态需要 {values:N0} 个数值槽，超过既有 {NonSequentialDocument.MaximumDetectorPixelWavelengths:N0} 限额。");
    }
    internal static long NumericSlots(NonSequentialDocument document, Guid? detector = null)
    {
        // Detector accumulators use physical wavelength values, so repeated editor
        // rows share one bin while retaining their separate emission weights.
        var wavelengths = document.Wavelengths.Select(w => w.Nanometers).Distinct().Count();
        var pixels = document.Objects.Where(o => o.Enabled).Select(o => o.Parameters).OfType<DetectorRectangleParameters>()
            .Sum(d => (long)d.PixelsX * d.PixelsY);
        if (detector is { } id)
        { var p = (DetectorRectangleParameters)document.Objects.Single(o => o.Id == id).Parameters; pixels = (long)p.PixelsX * p.PixelsY; }
        if (!document.TraceSettings.UsePolarization && !document.TraceSettings.CoherentDetection && !HasPsf(document))
            return checked(pixels * wavelengths * 8L);
        var groups = document.Objects.Where(o => o.Enabled && o.Parameters is SourceParameters)
            .SelectMany(o => SourceWavelengths(document, (SourceParameters)o.Parameters)
                .Select(w => (w, ((SourceParameters)o.Parameters).Physics?.CoherenceGroup ?? o.Id.ToString("N"))))
            .Distinct().Count();
        // Include mode sums, Stokes planes and immutable output copies in the established numerical-value cap.
        return checked(pixels * (18L * wavelengths + (document.TraceSettings.CoherentDetection ? 40L * Math.Max(1, groups) : 0)
            + (HasPsf(document) ? 12L * Math.Max(1, groups) : 0)));
    }

    internal static bool CanUseSparseDetector(NonSequentialDocument document) =>
        document.TraceSettings.UsePolarization && !document.TraceSettings.CoherentDetection && !HasPsf(document)
        && !document.Objects.Any(o => o.Enabled && o.Parameters is DetectorRectangleParameters { Polar: not null });

    internal static long ScalarSlots(NonSequentialDocument document, Guid? detector = null)
    {
        var waves = document.Wavelengths.Select(w => w.Nanometers).Distinct().Count();
        var pixels = document.Objects.Where(o => o.Enabled && (detector is null || detector == o.Id))
            .Select(o => o.Parameters).OfType<DetectorRectangleParameters>().Sum(d => (long)d.PixelsX * d.PixelsY);
        return checked(pixels * waves * 8L);
    }

    internal static bool HasPsf(NonSequentialDocument document) => document.Objects.Any(o => o.Enabled
        && o.Parameters is DetectorRectangleParameters { PsfWavelengthNumber: > 0 });

    internal static IEnumerable<double> SourceWavelengths(NonSequentialDocument document, SourceParameters source) =>
        source.WavelengthNumber > 0 ? [document.Wavelengths[source.WavelengthNumber - 1].Nanometers]
        : source.Physics?.Spectrum is { Count: > 0 } spectrum ? spectrum.Where(w => w.RelativePower > 0).Select(w => w.Nanometers)
        : document.Wavelengths.Where(w => w.Weight > 0).Select(w => w.Nanometers);
}

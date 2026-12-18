using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.StrayLight;

public sealed record IrisCheck(double DiameterPercent, int Rays, int Blocked, int MissingBundles, string? Issue)
{
    public bool Complete => Rays > 0 && MissingBundles == 0 && Issue == null;
}

/// <summary>Size the nonmoving parts over the same range regardless of the
/// displayed opening. Keep the full prescription and each ray set separate.</summary>
internal sealed class IrisSweep
{
    private readonly Dictionary<double, ImagingBundle> _samples = [];
    public ImagingBundle Envelope { get; }
    public ImagingBundle Active { get; }

    public IrisSweep(Optic input, Diaphragm iris, ImagingBundle full, double selected)
    {
        double maximum = iris.Radius!.Value;
        _samples.Add(100, full);
        ImagingBundle Trace(double percent)
        {
            ComputationCancellation.ThrowIfCancellationRequested();
            double radius = maximum * percent / 100;
            if (radius < .001) throw new ArgumentException("光圈通光直径不能小于 0.002 mm。");
            var copy = input.Clone();
            LensSection.SetOpening(copy, iris.Surface!.Value, radius);
            return new ImagingBundle(copy);
        }
        for (int pct = 95; pct >= 5 && maximum * pct / 100 >= .001; pct -= 5)
            _samples.Add(pct, Trace(pct));
        Envelope = new ImagingBundle(_samples.Values.ToArray());
        // Arbitrary entered diameters get an exact check, without changing the
        // seat dimensions between two positions of the same mechanism.
        if (!_samples.TryGetValue(selected, out var active)) _samples.Add(selected, active = Trace(selected));
        Active = active;
    }

    internal static IReadOnlyList<HousingPart> At(IReadOnlyList<HousingPart> parts, Diaphragm iris, double percent)
    {
        if (percent == 100) return parts;
        double full = iris.Radius!.Value, open = full * percent / 100;
        var moved = parts.ToArray();
        int index = iris.PartNumber!.Value - 1;
        var blade = moved[index];
        moved[index] = blade with
        {
            Profile = Array.AsReadOnly(blade.Profile.Select(v => v.R == iris.OuterRadius ? v : (v.Z, open + (v.R - full))).ToArray())
        };
        return Array.AsReadOnly(moved);
    }

    internal IrisCheck[] Check(LensSection section, BarrelDesign design)
    {
        var iris = design.Stops.Single(d => d.Style == StopStyle.Iris);
        return _samples.OrderByDescending(p => p.Key).Select(pair =>
        {
            var bundle = pair.Value;
            var parts = At(design.Parts, iris, pair.Key);
            string? issue = bundle.Diagnostic;
            try { SectionCheck.Verify(section, parts); }
            catch (Exception ex) when (ex is NotSupportedException or InvalidDataException) { issue = ex.Message; }
            int blocked = bundle.Blocked(parts, section);
            return new IrisCheck(pair.Key, bundle.Count, blocked, bundle.MissingBundles, issue);
        }).ToArray();
    }
}

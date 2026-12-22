using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.LensDfm;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class PrescriptionService
{
    public Task<LensDfmReportDto> AnalyzeLensDfmAsync(LensDfmRequestDto request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string name;
        OpticalSurface[] rows;
        lock (Gate)
        {
            name = Runtime.CurrentOptic.Name;
            rows = Runtime.Surfaces.Select(s => s.Clone()).ToArray();
        }
        var sizes = new Dictionary<int, double>(request.Diameters);
        return Task.Run(() =>
        {
            using var cancellation = ComputationCancellation.Push(cancellationToken);
            var source = new Optic(name);
            source.SurfaceGroup.Replace(rows);
            var config = DfmConfig.Load(request.Profile);
            var results = LensManufacturabilityAnalyzer.AnalyzeAllLenses(source, config, lens => lens with
            {
                Diameter = sizes.TryGetValue(lens.Front.Number, out var d) ? d : null,
                Allowance = request.Allowance
            });
            var elements = results.Select(r => ProjectLens(r, rows[r.FrontNumber], rows[r.BackNumber])).ToArray();
            return new LensDfmReportDto(elements, () => DfmExport.ToCsv(results));
        }, cancellationToken);
    }

    private static LensDfmElementDto ProjectLens(LensManufacturabilityResult r, OpticalSurface first, OpticalSurface second)
    {
        ComputationCancellation.ThrowIfCancellationRequested();
        var g = r.Geometry;
        var diameter = r.Checks.FirstOrDefault(x => x.RuleId == "MechanicalDiameter");
        var checks = r.Checks.Select(c => new LensDfmCheckDto(c.RuleId, c.Category.ToString(),
            Enum.Parse<LensDfmState>(c.Status.ToString()), c.SurfaceNumber, c.Value, c.Unit, c.Lower, c.Upper,
            c.Radius, c.Estimated, c.HardLimit)).ToArray();
        static double ClearRadius(OpticalSurface s) =>
            s.PhysicalAperture is CircularAperture circle ? circle.Radius : s.SemiDiameter;
        var clear = Math.Min(ClearRadius(first), ClearRadius(second));
        var preview = g == null && diameter?.Status == DfmStatus.Unknown &&
            !r.Checks.Any(c => c.Status is DfmStatus.Invalid or DfmStatus.Unsupported);
        var points = new List<LensDfmPointDto>();
        if (g != null)
        {
            clear = r.Surfaces.Min(x => x.ClearDiameter) / 2;
            double Boundary(int number) => r.Checks.FirstOrDefault(c => c.RuleId == "FlatRim" && c.SurfaceNumber == number)?.Value
                ?? double.PositiveInfinity;
            var rim = Boundary(first.Number);
            foreach (var p in g.Distribution)
            {
                var z = first.Geometry.Sag(Math.Min(rim, p.Radius), 0);
                points.Add(new(p.Radius, z, z + p.Thickness, p.Thickness));
            }
        }
        else if (preview && clear > 0 && double.IsFinite(first.Thickness) &&
            ManufacturingProfileGeometry.IsSupported(first.Geometry) && ManufacturingProfileGeometry.IsSupported(second.Geometry))
        {
            // With no OD, draw only the common clear aperture. Never submit it as a mechanical size.
            for (var i = 0; i <= 96; i++)
            {
                var radius = clear * i / 96;
                if (ManufacturingProfileGeometry.Sag(first.Geometry, radius) is not double z1 ||
                    ManufacturingProfileGeometry.Sag(second.Geometry, radius) is not double z2)
                {
                    points.Clear();
                    break;
                }
                points.Add(new(radius, z1, first.Thickness + z2, first.Thickness + z2 - z1));
            }
        }
        return new(r.LensNumber, r.FrontNumber, r.BackNumber, r.Material, r.Assessment.Grade, r.Assessment.Preliminary,
            first.Thickness, diameter?.Value, g?.ProcessDiameter, g?.EdgeThickness, g?.ProcessEdgeThickness,
            g?.Minimum.Thickness, g?.Minimum.Radius, clear, preview, diameter?.Estimated == true, points, checks);
    }
}

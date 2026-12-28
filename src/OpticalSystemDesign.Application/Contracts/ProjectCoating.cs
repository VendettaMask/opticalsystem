using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Coatings;

namespace OpticalSystemDesign.Application.Contracts;

public sealed record ProjectCoatings(IReadOnlyList<ProjectCoating> Entries, double[] WavelengthsNm, double PrimaryNm);

public sealed record ProjectCoating(string Id, string Name, string Location, string Description,
    Func<SurfaceCoatingResponse>? Open = null, IReadOnlyList<CoherentFilm>? Layers = null,
    string? Reference = null, double[]? DiscreteNm = null, bool ConstantPower = false);

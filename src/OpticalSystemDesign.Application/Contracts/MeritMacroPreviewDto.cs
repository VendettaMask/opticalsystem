namespace OpticalSystemDesign.Application.Contracts;

public sealed record MeritMacroPreviewDto(IReadOnlyDictionary<int, double> Results, string Output);

namespace OpticalSystemDesign.Application.Contracts;

public sealed record LensDfmRequestDto(string Profile, double? Allowance, IReadOnlyDictionary<int, double> Diameters);

public sealed record LensDfmReportDto(IReadOnlyList<LensDfmElementDto> Elements, Func<string> ExportCsv);

public sealed record LensDfmElementDto(int Number, int Front, int Back, string Material, string? Grade, bool Preliminary,
    double Center, double? Diameter, double? ProcessDiameter, double? Edge, double? ProcessEdge,
    double? Minimum, double? MinimumRadius, double ClearRadius, bool Preview, bool EstimatedDiameter,
    IReadOnlyList<LensDfmPointDto> Profile, IReadOnlyList<LensDfmCheckDto> Checks);

public readonly record struct LensDfmPointDto(double Radius, double FrontZ, double BackZ, double Thickness);

public enum LensDfmState { Pass, Warning, HighRisk, Critical, Invalid, Unknown, NotApplicable, Unsupported }
public sealed record LensDfmCheckDto(string Id, string Category, LensDfmState State, int? Surface,
    double? Value, string Unit, double? Lower, double? Upper, double? Radius, bool Estimated, bool HardLimit);

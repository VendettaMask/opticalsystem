namespace OpticalSystemDesign.Application.Contracts;

public sealed record ConstructionHologramDto(int SurfaceNumber, string SurfaceLabel,
    bool IsBound, string? FirstSystem, string? SecondSystem, int Order);

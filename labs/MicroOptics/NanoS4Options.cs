using System.Text.Json.Serialization;

namespace OpticalSystemDesign.MicroOptics;

// Effective scalar branches in S4.cpp::Simulation_ComputeLayerModes.
// Kottke and Experimental each bypass the polarization switch in S4.
public enum NanoS4Form
{
    Closed, Normal, Vector, Jones, Fft, FftNormal, FftVector, FftJones, Subpixel, Experimental
}

public sealed record NanoS4Options(NanoS4Form Form = NanoS4Form.Closed, int Resolution = 8,
    bool Lanczos = false, double Width = 1, int Power = 1, bool Circular = false)
{
    [JsonIgnore] public bool Discrete => Form is NanoS4Form.Fft or NanoS4Form.FftNormal or NanoS4Form.FftVector
        or NanoS4Form.FftJones or NanoS4Form.Subpixel;
    [JsonIgnore] public bool Jones => Form is NanoS4Form.Jones or NanoS4Form.FftJones;
    [JsonIgnore] public bool Normal => Form is NanoS4Form.Normal or NanoS4Form.FftNormal;
    [JsonIgnore] public bool Polarized => Normal || Jones || Form is NanoS4Form.Vector or NanoS4Form.FftVector;
    [JsonIgnore] public bool NeedsControl => Form != NanoS4Form.Closed || Lanczos;
    [JsonIgnore] public bool HasGrid => Discrete || Polarized;
    [JsonIgnore] public bool SupportsLanczos => Form is not (NanoS4Form.Experimental or NanoS4Form.Subpixel);

    internal void Validate()
    {
        if (!Enum.IsDefined(Form) || Resolution is < 2 or > 64 ||
            !double.IsFinite(Width) || Width <= 0 || Power < 1 || (Lanczos && !SupportsLanczos))
            throw new InvalidDataException("请检查 S4 分解选项、分辨率和 Lanczos 参数。");
    }
}

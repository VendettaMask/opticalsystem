using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Application.Mapping;

internal static class LensLengthUnitMapping
{
    internal static LensLengthUnitDto ToDto(this LensLengthUnit unit) => unit switch
    {
        LensLengthUnit.Millimeter => LensLengthUnitDto.Millimeter,
        LensLengthUnit.Centimeter => LensLengthUnitDto.Centimeter,
        LensLengthUnit.Meter => LensLengthUnitDto.Meter,
        LensLengthUnit.Inch => LensLengthUnitDto.Inch,
        _ => throw new ArgumentOutOfRangeException(nameof(unit))
    };

    internal static LensLengthUnit ToCore(this LensLengthUnitDto unit) => unit switch
    {
        LensLengthUnitDto.Millimeter => LensLengthUnit.Millimeter,
        LensLengthUnitDto.Centimeter => LensLengthUnit.Centimeter,
        LensLengthUnitDto.Meter => LensLengthUnit.Meter,
        LensLengthUnitDto.Inch => LensLengthUnit.Inch,
        _ => throw new ArgumentOutOfRangeException(nameof(unit))
    };
}

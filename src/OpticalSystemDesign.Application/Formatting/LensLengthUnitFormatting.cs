using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Mapping;
using OpticalSystemDesign.Core.Domain;

namespace OpticalSystemDesign.Application.Formatting;

public static class LensLengthUnitFormatting
{
    public static double Millimeters(this LensLengthUnitDto unit) => unit.ToCore().Millimeters();
    public static string Symbol(this LensLengthUnitDto unit) => unit.ToCore().Symbol();
}

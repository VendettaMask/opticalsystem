using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Visualization;

namespace OpticalSystemDesign.Application.Mapping;

internal static class LayoutRayPatternMapping
{
    internal static LayoutRayPattern ToCore(this LayoutRayPatternDto value) => value switch
    {
        LayoutRayPatternDto.PupilRing => LayoutRayPattern.PupilRing,
        LayoutRayPatternDto.XYFan => LayoutRayPattern.XYFan,
        LayoutRayPatternDto.XFan => LayoutRayPattern.XFan,
        LayoutRayPatternDto.YFan => LayoutRayPattern.YFan,
        _ => throw new ArgumentOutOfRangeException(nameof(value))
    };
}

// Ported from NanoComp/meep v1.25.0. Copyright (C) 2005-2022
// Massachusetts Institute of Technology. GPL-2.0-or-later.
// See third_party/meep/README.md for upstream file and function mappings.
using System.Text.Json.Serialization;

namespace OpticalSystemDesign.MicroOptics;

[JsonConverter(typeof(JsonStringEnumConverter<NanoWall>))]
public enum NanoWall { Pml, Metallic, Periodic }

// boundaries.cpp::set_boundary, use_bloch(k=0), on_metal_boundary.
// Low and high refer to physical coordinates, including the z axis.
public sealed record NanoFiniteBoundaries(NanoWall XLow = NanoWall.Pml, NanoWall XHigh = NanoWall.Pml,
    NanoWall YLow = NanoWall.Pml, NanoWall YHigh = NanoWall.Pml,
    NanoWall ZLow = NanoWall.Pml, NanoWall ZHigh = NanoWall.Pml)
{
    internal NanoWall Low(int d) => d == 0 ? XLow : d == 1 ? YLow : ZLow;
    internal NanoWall High(int d) => d == 0 ? XHigh : d == 1 ? YHigh : ZHigh;
    internal void Validate(NanoFiniteDomain domain)
    {
        for (int d = 0; d < 3; d++)
            if (!Enum.IsDefined(Low(d)) || !Enum.IsDefined(High(d)) ||
                (Low(d) == NanoWall.Periodic) != (High(d) == NanoWall.Periodic))
                throw new InvalidDataException("周期边界须同时设置在同一轴的两端。");
        if (domain.SolveCw != null || domain.Media?.Any(m =>
            m.Electric.Concat(m.Magnetic).Any(p => p.Noise != 0)) == true)
            throw new InvalidDataException("自定义边界暂不支持连续波求解与噪声极点。");
    }
}

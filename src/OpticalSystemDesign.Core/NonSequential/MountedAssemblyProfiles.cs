using OpticalSystemDesign.Core.Geometries;

namespace OpticalSystemDesign.Core.NonSequential;

// A coaxial glass blank has a cylindrical OD. Its two faces can have
// different cap radii. The intervening flat annuli end at the same OD.
internal sealed class MountedAssemblyProfiles
{
    internal RadialProfile[] Profiles { get; }
    internal double MinimumZ { get; }
    internal double MaximumZ { get; }

    internal MountedAssemblyProfiles(IReadOnlyList<NonSequentialOpticalInterface> faces)
    {
        Profiles = new RadialProfile[faces.Count];
        var outside = NonSequentialOpticalInterface.Identity(faces[0].MaterialBefore);
        MinimumZ = double.PositiveInfinity;
        MaximumZ = double.NegativeInfinity;
        for (int i = 0; i < faces.Count; i++)
        {
            var f = faces[i];
            if (f.Frame is { } frame && (frame.Origin.X != 0 || frame.Origin.Y != 0 ||
                frame.Origin.Z != f.VertexZMillimeters || frame.AxisZ.X != 0 || frame.AxisZ.Y != 0 || frame.AxisZ.Z != 1))
                throw new NotSupportedException("含平面安装边的镜组需要共轴界面。");
            var profile = new RadialProfile(f.Geometry, f.VertexZMillimeters, f.CapRadius, f.MechanicalSemiDiameterMillimeters);
            Profiles[i] = profile;
            var bounds = profile.Bounds(0, profile.Radius);
            MinimumZ = Math.Min(MinimumZ, bounds.Low);
            MaximumZ = Math.Max(MaximumZ, bounds.High);
            if (i == 0) continue;
            var previous = Profiles[i - 1];
            if (NonSequentialOpticalInterface.Identity(f.MaterialBefore) != outside && previous.Radius != profile.Radius)
                throw new InvalidDataException("含平面安装边的同一玻璃两端必须具有相同外径。");
            if (!previous.Clears(profile, 1e-9))
                throw new InvalidDataException($"S{faces[i - 1].SourceSurfaceNumber}–S{f.SourceSurfaceNumber} 曲面或安装边间隙不足。");
        }
    }
}

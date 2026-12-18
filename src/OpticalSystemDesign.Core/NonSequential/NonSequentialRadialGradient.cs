using OpticalSystemDesign.Core.Backend;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Radial index law in the local frame of one solid. All lengths are in mm.</summary>
public sealed record NonSequentialRadialGradient(
    double MaximumStep, double BaseIndex, double Quadratic, double Linear = 0, double PeriodX = 0, double PeriodY = 0)
{
    internal void Validate(NonSequentialObjectDefinition item, BoxParameters box)
    {
        if (box is not
            {
                Behavior: NonSequentialSurfaceBehavior.Refractive, Grating: null, Waveplate: null,
                Slide: null, GaussianScattering: null, AbgScattering: null, LambertianSettings: null
            }
            || !string.Equals(box.Material, "Air", StringComparison.OrdinalIgnoreCase)
            || box.IdealCoatings?.Faces.Any(f => f.FaceNumber is < 1 or > 3) == true
            || item.ContainingObjectId is not null || item.SurfaceBsdf is not null)
            throw new NotSupportedException("矩形梯度介质不支持附加材料、嵌套、特殊界面或散射。");
        ValidateRadius(double.Hypot(box.WidthMillimeters, box.HeightMillimeters) * 0.5);
    }

    internal void Validate(NonSequentialObjectDefinition item, MeshObjectParameters mesh, NonSequentialMeshAsset asset)
    {
        if (mesh is not
            {
                Behavior: NonSequentialSurfaceBehavior.Refractive, TwoSided: true, Grating: null, Waveplate: null,
                Slide: null, BulkScatter: null, GaussianScattering: null, AbgScattering: null, LambertianSettings: null
            }
            || !string.Equals(mesh.Material, "Air", StringComparison.OrdinalIgnoreCase)
            || item.ContainingObjectId is not null || item.SurfaceBsdf is not null)
            throw new NotSupportedException("梯度多面体需要独立的双面折射体。");
        if (asset.HasGeometry)
        {
            _ = NonSequentialGradientPolyhedra.Get(asset);
            // A GRIN1 POB describes phase index, including positive sub-unity
            // values at a corner. Never clamp its law or change Snell's ratio.
            ValidateRadius(asset.GetGeometry().Vertices.Max(p => double.Hypot(p.X, p.Y)), polygon: true);
        }
    }

    internal void Validate(NonSequentialObjectDefinition item, StandardLensParameters lens)
    {
        if (lens is not
            {
                FrontRadiusMillimeters: 0, BackRadiusMillimeters: 0, FrontConic: 0, BackConic: 0,
                InnerRadiusMillimeters: 0, Fresnel: null, Toroid: null, MaterialSourceId: null,
                Behavior: NonSequentialSurfaceBehavior.Refractive, Grating: null, Waveplate: null,
                Slide: null, BulkScatter: null, AbgScattering: null, LambertianSettings: null
            }
            || !lens.CylinderBlockFaceNumbers && (lens.IdealCoatings is not null || lens.GaussianScattering is not null)
            || lens.IdealCoatings?.Faces.Any(f => f.FaceNumber is < 1 or > 3) == true
            || !string.Equals(lens.Material, "Air", StringComparison.OrdinalIgnoreCase)
            || (lens.FrontClearRadius ?? lens.SemiDiameterMillimeters) != lens.SemiDiameterMillimeters
            || (lens.BackClearRadius ?? lens.SemiDiameterMillimeters) != lens.SemiDiameterMillimeters
            || (lens.BackMechanicalRadius ?? lens.SemiDiameterMillimeters) != lens.SemiDiameterMillimeters
            || item.ContainingObjectId is not null || item.SurfaceBsdf is not null)
            throw new NotSupportedException("径向梯度介质仅支持无嵌套和附加材料的等径平端圆柱。");
        ValidateRadius(lens.SemiDiameterMillimeters);
    }

    private void ValidateRadius(double edge, bool polygon = false)
    {
        if (!double.IsFinite(MaximumStep) || MaximumStep <= 0 || !double.IsFinite(BaseIndex) || BaseIndex < 1
            || !double.IsFinite(Quadratic) || !double.IsFinite(Linear) || !double.IsFinite(PeriodX)
            || !double.IsFinite(PeriodY) || PeriodX < 0 || PeriodY < 0 || (PeriodX == 0) != (PeriodY == 0))
            throw new InvalidDataException("径向梯度折射率参数无效。步长必须为正，两个周期应同时为零或同时为正。");
        if (PeriodX > 0) edge = Math.Min(edge, double.Hypot(PeriodX, PeriodY) / 2);
        Check(edge);
        if (Quadratic != 0) Check(Math.Clamp(-Linear / (2 * Quadratic), 0, edge));
        void Check(double r)
        {
            var index = BaseIndex + Quadratic * r * r + Linear * r;
            if (polygon && (!double.IsFinite(index) || index <= 0))
                throw new InvalidDataException("梯度多面体内部的折射率必须有限且为正。");
            if (!polygon && (!double.IsFinite(index) || index < 1))
                throw new InvalidDataException("整个通光孔径内的折射率必须有限且不小于 1。");
        }
    }

    // The ray equation uses p = n u, dr/dt = p and dp/dt = n grad(n).
    internal (double Index, Vector3D Force) Sample(Vector3D point)
    {
        var x = point.X;
        var y = point.Y;
        if (PeriodX > 0)
        {
            x = Center(x, PeriodX);
            y = Center(y, PeriodY);
        }
        var rr = x * x + y * y;
        var r = Math.Sqrt(rr);
        var n = BaseIndex + Quadratic * rr + Linear * r;
        var factor = 2 * Quadratic + (r == 0 ? 0 : Linear / r);
        return (n, new(factor * x * n, factor * y * n, 0));

        static double Center(double value, double period)
        {
            var offset = Math.Abs(value) - 0.5 * period;
            return offset <= 0 ? value : value - Math.CopySign(period * Math.Ceiling(offset / period), value);
        }
    }
}

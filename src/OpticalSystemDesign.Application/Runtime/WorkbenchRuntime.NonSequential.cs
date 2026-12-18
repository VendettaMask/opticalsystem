using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    internal void UpdateMixedSource(NonSequentialDocument document, string status)
    {
        document.Validate();
        var previous = CurrentNonSequentialDocument.ZemaxSource!.BuildMixedSystem();
        var next = document.ZemaxSource!.BuildMixedSystem();
        var working = CaptureDocument();
        if (previous.Configurations.Count != working.Configurations.Count || next.Configurations.Count != working.Configurations.Count)
            throw new InvalidOperationException("顺序配置数量已改变，无法映射组内对象编辑。");
        for (int c = 0; c < working.Configurations.Count; c++)
        {
            var surfaces = working.Configurations[c].SurfaceGroup.Items;
            var before = previous.Configurations[c].SurfaceGroup.Items;
            var after = next.Configurations[c].SurfaceGroup.Items;
            if (surfaces.Count != before.Count || after.Count != before.Count)
                throw new InvalidOperationException("顺序表面数量已改变，无法映射组内对象编辑。");
            for (int i = 0; i < surfaces.Count; i++)
            {
                if (before[i].Geometry is Core.Geometries.MixedGroupGeometry)
                {
                    if (surfaces[i].Geometry is not Core.Geometries.MixedGroupGeometry || after[i].Geometry is not Core.Geometries.MixedGroupGeometry)
                        throw new InvalidOperationException("顺序组端口已改变，无法应用源对象编辑。");
                    surfaces[i].Geometry = after[i].Geometry.Clone();
                }
                // A port edit can move a solved image plane. Preserve independent edits to the surrounding prescription.
                if (before[i].Thickness != after[i].Thickness && surfaces[i].Thickness == before[i].Thickness)
                    surfaces[i].Thickness = after[i].Thickness;
                if (before[i].CoordinateSystem.Origin != after[i].CoordinateSystem.Origin
                    && surfaces[i].CoordinateSystem.Origin == before[i].CoordinateSystem.Origin)
                    surfaces[i].CoordinateSystem = surfaces[i].CoordinateSystem with { Origin = after[i].CoordinateSystem.Origin };
            }
        }
        CommitComputedDocument(working with { NonSequentialDocument = document }, status);
    }

    public void ReplaceNonSequentialDocument(NonSequentialDocument document, string status)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (document.ZemaxSource is not null && ReferenceEquals(document.ZemaxSource, _nonSequentialDocument.ZemaxSource))
            throw new InvalidOperationException("请在源文件对象表中选择参数并应用修改。");
        document.Validate();
        CaptureCurrentState();
        _nonSequentialDocument = document.Clone();
        SetStatus(status);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }
}

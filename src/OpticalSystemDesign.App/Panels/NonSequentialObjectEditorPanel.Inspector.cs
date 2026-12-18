using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using CoreSurfaceBehavior = OpticalSystemDesign.Core.NonSequential.NonSequentialSurfaceBehavior;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class NonSequentialObjectEditorPanel
{
    private Control[] TakePropertyFields(int start)
    {
        var children = _parameters.Children.Skip(start).ToArray();
        foreach (var child in children) _parameters.Children.Remove(child);
        return children;
    }

    private void AddPropertyGroup(string key, string title, IEnumerable<Control> children, bool expanded = true)
    {
        var content = new StackPanel { Spacing = 6 };
        foreach (var child in children) content.Children.Add(child);
        if (content.Children.Count == 0) return;
        if (!expanded || key.StartsWith("bsdf-", StringComparison.Ordinal))
        {
            _parameters.Children.Add(PropertySection(key, title, content, expanded));
            return;
        }

        content.Name = "nsc-section-" + key;
        content.Spacing = 8;
        var caption = new TextBlock { Name = "nsc-heading-" + key, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        UiLocalization.BindLanguage(caption, () => caption.Text = UiLocalization.Text(title));
        var rule = new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center };
        rule.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Border);
        Grid.SetColumn(rule, 1);
        content.Children.Insert(0, new Grid
        {
            ColumnDefinitions = new("Auto,*"),
            ColumnSpacing = 12,
            Margin = new Thickness(0, 4, 0, 2),
            Children = { caption, rule }
        });
        _parameters.Children.Add(content);
    }

    private void GroupObjectFields(int start, NonSequentialObjectParameters parameters)
    {
        var children = TakePropertyFields(start);
        var material = new List<Control>(); var sampling = new List<Control>();
        var detection = new List<Control>(); var geometry = new List<Control>(); var info = new List<Control>();
        var diffraction = new List<Control>(); var bulk = new List<Control>(); var coatings = new List<Control>();
        var scatter = new List<Control>(); var abg = new List<Control>(); var crystal = new List<Control>();
        foreach (var child in children)
        {
            var group = (child.Tag as string) switch
            {
                "material" or "materialSource" or "before" or "after" or "behavior" or "twoSided"
                    or "mirrorEnabled" or "mirrorN" or "mirrorK" => material,
                "pixelsX" or "pixelsY" => sampling,
                "frontOnly" or "absorb" or "normalizeCoherent" or "psfWave" or "mirroring" => detection,
                "spectralBins" or "spectralMin" or "spectralMax" => detection,
                "mesh-info" => info,
                "pixelInterpolation" or "polarReflective" or "polarizationComponent" or "angleXMin" or "angleXMax" or "angleYMin" or "angleYMax" => detection,
                string key when key.StartsWith("scatter", StringComparison.Ordinal) || key.StartsWith("importance", StringComparison.Ordinal) => scatter,
                string key when key.StartsWith("grating", StringComparison.Ordinal) => diffraction,
                string key when key.StartsWith("abg", StringComparison.Ordinal) => abg,
                string key when key.StartsWith("crystal", StringComparison.Ordinal) => crystal,
                "bulkMeanPath" or "bulkAngle" or "shiftFrom" or "shiftTo" or "shiftWeight" => bulk,
                "plExtinction" or "plWave" or "plDensity" => bulk,
                string key when key.StartsWith("idealT", StringComparison.Ordinal) || key.StartsWith("table", StringComparison.Ordinal) => coatings,
                _ => geometry
            };
            group.Add(child);
        }
        AddPropertyGroup("geometry", parameters is DetectorRectangleParameters ? "探测面" : parameters is OpticalAssemblyParameters ? "组件处方"
            : parameters is NullObjectParameters ? "坐标参考" : "几何参数", geometry);
        AddPropertyGroup("material", "材料与交互", material);
        AddPropertyGroup("crystal", "双折射", crystal);
        AddPropertyGroup("diffraction", "衍射光栅", diffraction);
        AddPropertyGroup("scatter-model", "散射与采样", scatter);
        AddPropertyGroup("abg", "ABg 反射散射", abg);
        AddPropertyGroup("bulk", "角度体散射", bulk);
        AddPropertyGroup("ideal-coatings", "逐面理想膜", coatings);
        AddPropertyGroup("detector-sampling", "像素采样", sampling);
        AddPropertyGroup("detector-behavior", "探测设置", detection);
        AddPropertyGroup("mesh-info", "网格信息", info, expanded: false);
    }

    private void GroupScatteringFields(int start, bool hasMeasuredData)
    {
        var children = TakePropertyFields(start);
        var basic = new List<Control>(); var files = new List<Control>(); var spectrum = new List<Control>();
        var cornell = new List<Control>(); var speos = new List<Control>(); var axis = new List<Control>();
        foreach (var child in children)
        {
            var group = (child.Tag as string) switch
            {
                "lambertian" or "diffuseReflectance" or "bsdf-basic-note" => basic,
                "bsdf-astm-incidence" or "bsdf-astm-log" or "bsdf-astm-log-scale" => cornell,
                string key when key.StartsWith("bsdf-speos-", StringComparison.Ordinal) => speos,
                string key when key.StartsWith("bsdf-axis-", StringComparison.Ordinal) => axis,
                string key when key.StartsWith("bsdf-zemax-", StringComparison.Ordinal) => spectrum,
                "bsdf-calibration" or "bsdf-spectrum-note" => spectrum,
                _ => files
            };
            group.Add(child);
        }
        AddPropertyGroup("scattering", "表面散射", basic);
        AddPropertyGroup("bsdf-file", "BSDF 文件", files, hasMeasuredData);
        AddPropertyGroup("bsdf-spectrum", "BSDF 光谱与校准", spectrum, expanded: false);
        AddPropertyGroup("bsdf-cornell", "Cornell 导入选项", cornell, expanded: false);
        AddPropertyGroup("bsdf-speos", "Speos 导入选项", speos, expanded: false);
        AddPropertyGroup("bsdf-axis", "散射材料轴", axis, expanded: false);
    }

    private void AddAssemblyProperties(OpticalAssemblyParameters parameters)
    {
        _parameters.Children.Add(new TextBlock { Text = "完整顺序光学组件。各面处方随工程冻结；修改处方后重新转换。", TextWrapping = TextWrapping.Wrap });
        foreach (var face in parameters.Assembly.Interfaces)
        {
            var content = new StackPanel { Spacing = 6 };
            content.Children.Add(new TextBlock
            {
                Name = $"nsc-interface-{face.SourceSurfaceNumber}",
                Text = $"S{face.SourceSurfaceNumber} {face.SourceLabel} · z={face.VertexZMillimeters:G8} mm · SD={face.SemiDiameterMillimeters:G6} / 机械半径={face.MechanicalSemiDiameterMillimeters:G6} mm · 旋转={face.RollDegrees:G6}° · {face.MaterialBeforeName} → {face.MaterialAfterName} · {face.Coating.Kind} · {(face.Aperture?.Kind ?? "无显式光阑")}",
                TextWrapping = TextWrapping.Wrap
            });
            if (face.Frame is { } frame)
                content.Children.Add(new TextBlock
                {
                    Name = $"nsc-frame-{face.SourceSurfaceNumber}",
                    Text = $"{face.GeometryKind} · {face.SurfaceGeometry!.Coefficients.Count} 个系数 · XYZ=({frame.Origin.X:G8}, {frame.Origin.Y:G8}, {frame.Origin.Z:G8}) mm · 轴=({frame.AxisZ.X:G6}, {frame.AxisZ.Y:G6}, {frame.AxisZ.Z:G6})",
                    TextWrapping = TextWrapping.Wrap
                });
            _parameters.Children.Add(PropertySection("assembly-face-" + face.SourceSurfaceNumber, "表面处方", content, expanded: false,
                header: () => UiLocalization.Format("表面 {0} · {1}", face.SourceSurfaceNumber, face.SourceLabel)));
        }
    }

    private static Button InspectorButton(string text)
    {
        var caption = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        var button = CommandButton(text); button.Content = caption;
        button.MinWidth = 0; button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        UiLocalization.BindLanguage(button, () =>
        { caption.Text = UiLocalization.Text(text); AutomationProperties.SetName(button, UiLocalization.Text(text)); });
        return button;
    }

    private static void InspectorChoices(ComboBox combo, Func<object, string> label) =>
        combo.ItemTemplate = new FuncDataTemplate<object>((item, _) =>
        {
            var text = UiLocalization.Preserve(new TextBlock { TextWrapping = TextWrapping.Wrap });
            UiLocalization.BindLanguage(text, () => text.Text = item is null ? string.Empty : UiLocalization.Text(label(item)));
            return text;
        });

    private static string InspectorChoiceLabel(object item) => item switch
    {
        Core.NonSequential.NonSequentialBulkScatterMode.Many => "多次",
        Core.NonSequential.NonSequentialBulkScatterMode.Once => "仅一次",
        Core.NonSequential.NonSequentialBulkScatterMode.Never => "从不",
        Core.NonSequential.NonSequentialDetectorMirroring mode => NonSequentialDetectorDisplay.MirroringLabel(mode),
        NonSequentialSurfaceBehavior.Refractive => "折射",
        NonSequentialSurfaceBehavior.Reflective => "反射",
        NonSequentialSurfaceBehavior.Absorbing => "吸收",
        CoreSurfaceBehavior.Refractive => "折射",
        CoreSurfaceBehavior.Reflective => "反射",
        CoreSurfaceBehavior.Absorbing => "吸收",
        NonSequentialSourceApertureShape.Rectangle => "矩形",
        NonSequentialSourceApertureShape.Ellipse => "椭圆",
        NonSequentialSurfaceSourceAngularDistribution.LegacyUniformCone => "兼容均匀圆锥",
        NonSequentialSurfaceSourceAngularDistribution.VirtualPoint => "虚拟点",
        NonSequentialSurfaceSourceAngularDistribution.Cosine => "余弦分布",
        NonSequentialSurfaceSourceAngularDistribution.Gaussian => "高斯分布",
        NonSequentialVolumeSourceAngularDistribution.LegacyForwardCone => "兼容前向圆锥",
        NonSequentialVolumeSourceAngularDistribution.UniformSphere => "均匀球面分布",
        _ => item.ToString() ?? string.Empty
    };
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class NonSequentialObjectEditorPanel
{
    private readonly WrapPanel _propertyTabs = new() { Name = "nsc-property-tabs", Margin = new Thickness(8, 0) };
    private ScrollViewer _propertyScroll = null!;
    private string? _tabKey;
    private Guid? _tabObject;

    private Control BuildPropertyTabs()
    {
        var tabs = new ScrollViewer
        {
            MaxHeight = 124,
            Content = _propertyTabs,
            AllowAutoHide = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var border = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = tabs };
        border.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        border.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return border;
    }

    private void GroupDisplayFields()
    {
        var enabled = (Grid)_fields["objectEnabled"].Parent!;
        _parameters.Children.Remove(enabled);
        _commonFields.Children.Add(enabled);
        if (_visible.Parent is Panel parent) parent.Children.Remove(_visible);
        var axes = (Grid)_fields["drawLocalAxes"].Parent!;
        _parameters.Children.Remove(axes);
        _parameters.Children.Add(new StackPanel { Name = "nsc-section-display", Spacing = 6, Children = { _visible, axes } });
    }

    private void GroupSourceFields(int start)
    {
        var fields = TakePropertyFields(start).ToLookup(control => (control.Tag as string) switch
        {
            "rayFile" or "rayCount" or "ray-actions" => "file",
            "power" or "layout" or "analysis" or "fileRandomize" => "source",
            "wavelength" => "spectrum",
            "fileXCount" or "fileYCount" or "filePitchX" or "filePitchY" => "array",
            "unpolarized" or "jx" or "jy" or "px" or "py" or "polAxis" or "coherenceGroup" or "sourcePhase" or "coherenceLength" => "physics",
            "angularDistribution" or "sourceDistance" or "cosineExponent" or "gaussianX" or "gaussianY" or "sourceX" or "sourceY" or "minimumXHalfWidth" or "minimumYHalfWidth" => "angular",
            "prePropagation" or "bulkMode" => "advanced",
            _ => "geometry"
        });
        AddPropertyGroup("source-file", "光线文件", fields["file"]);
        AddPropertyGroup("source", "发射参数", fields["source"]);
        AddPropertyGroup("source-spectrum", "光谱", fields["spectrum"]);
        AddPropertyGroup("source-geometry", "光源几何", fields["geometry"]);
        AddPropertyGroup("source-array", "阵列", fields["array"]);
        AddPropertyGroup("source-angular", "角度分布", fields["angular"]);
        AddPropertyGroup("source-physics", "偏振与相干", fields["physics"]);
        AddPropertyGroup("source-advanced", "高级", fields["advanced"]);
    }

    // Keep each editor mounted for the lifetime of the draft. Switching pages must not recreate
    // file selections, complex shape editors or partially entered numbers.
    private void ShowPropertyTabs(ObjectRow? row)
    {
        _propertyTabs.Children.Clear();
        bool detector = _fields.ContainsKey("pixelsX") || _fields.ContainsKey("absorb");
        string Page(Control control) => control.Name switch
        {
            "nsc-section-display" => "display",
            "nsc-section-source" or "nsc-section-source-file" => "source",
            "nsc-section-source-spectrum" => "spectrum",
            "nsc-section-source-array" => "array",
            "nsc-section-source-advanced" => "advanced",
            "nsc-section-source-physics" => "polarization",
            "nsc-section-source-angular" => "angular",
            "nsc-section-geometry" when row?.Parameters is NullObjectParameters => "basic",
            "nsc-section-source-geometry" or "nsc-section-geometry" or "nsc-section-mesh-info" => "geometry",
            "nsc-section-material" or "nsc-section-batch-material" or "nsc-section-crystal" => "material",
            "nsc-section-ideal-coatings" => "coating",
            "nsc-section-scattering" or "nsc-section-abg" or "nsc-section-bulk" or "nsc-section-scatter-model" => "scatter",
            string key when key.StartsWith("nsc-section-bsdf-", StringComparison.Ordinal) => "scatter",
            "nsc-section-diffraction" => "diffraction",
            "nsc-section-detector-sampling" => "geometry",
            "nsc-section-detector-behavior" => "sampling",
            _ => "basic"
        };
        var sections = _parameters.Children.ToLookup(Page);
        var pages = new (string Key, string Title)[]
        {
            ("basic", "基本"), ("source", "光源"), ("geometry", detector ? "探测面" : "几何"),
            ("spectrum", "光谱"), ("array", "阵列"), ("angular", "角度分布"), ("polarization", "偏振"),
            ("material", "材料"), ("coating", "镀膜"), ("scatter", "散射"), ("diffraction", "衍射"),
            ("sampling", "采样"), ("advanced", "高级"), ("display", "绘制")
        }.Where(p => p.Key == "basic" || sections.Contains(p.Key)).ToArray();
        var buttons = new List<ToggleButton>();
        void Activate(string key)
        {
            _tabKey = key;
            _commonFields.IsVisible = row is not null && key == "basic";
            foreach (var section in sections)
                foreach (var child in section) child.IsVisible = section.Key == key;
            for (int i = 0; i < buttons.Count; i++) buttons[i].IsChecked = pages[i].Key == key;
            _propertyScroll.Offset = default;
        }
        foreach (var (key, label) in pages)
        {
            var button = UiLocalization.Preserve(new ToggleButton { Name = "nsc-tab-" + key });
            UiLocalization.BindLanguage(button, () => button.Content = UiLocalization.Text(label));
            button.Click += (_, _) => Activate(key);
            button.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Left or Key.Right)) return;
                int index = (buttons.IndexOf(button) + (e.Key == Key.Right ? 1 : -1) + buttons.Count) % buttons.Count;
                buttons[index].Focus();
                Activate(pages[index].Key);
                e.Handled = true;
            };
            buttons.Add(button);
            _propertyTabs.Children.Add(WorkspaceTab(button));
        }
        var same = _tabObject == row?.Id && pages.Any(p => p.Key == _tabKey);
        _tabObject = row?.Id;
        Activate(same ? _tabKey! : sections.Contains("source") ? "source" : sections.Contains("geometry") ? "geometry" : "basic");
    }
}

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using Avalonia.Styling;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class NonSequentialObjectEditorPanel
{
    private const double PaneHeaderHeight = 42;
    private readonly Button _copyCommand = new() { Name = "nsc-copy" };
    private readonly Button _pasteCommand = new() { Name = "nsc-paste", IsEnabled = false };
    private readonly Button _deleteCommand = new() { Name = "nsc-delete" };
    private readonly Border _propertyIcon = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _objectNumber = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _apply = CommandButton("应用");
    private readonly Button _revert = CommandButton("还原");
    private readonly Flyout _addObjectFlyout = new();
    private readonly Border _emptyScene = new() { Name = "nsc-empty-scene", IsVisible = false };
    private readonly StackPanel _commonFields = new() { Name = "nsc-common-fields", Spacing = 6 };
    private readonly StackPanel _inspectorFields = new() { Margin = new Thickness(12, 12, 8, 12), Spacing = 8 };
    private readonly TextBlock _propertyName = UiLocalization.Preserve(new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis });

    private static LocalIcon Glyph(string name, double size = 18) => new()
    {
        IconName = name,
        Width = size,
        Height = size,
        VerticalAlignment = VerticalAlignment.Center
    };

    private static LocalIconLabel MenuLabel(string icon, string caption)
    {
        var label = new LocalIconLabel(icon, caption, 18);
        label.Children.Add(Glyph("disclosure-expand", 12));
        return label;
    }

    private static Border PaneHeader(string name, Control content)
    {
        var header = new Border
        {
            Name = name,
            MinHeight = PaneHeaderHeight,
            Child = content,
            BorderThickness = new Thickness(0, 0, 0, 1)
        };
        header.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.TableHeader);
        header.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return header;
    }

    // Keep the native toggle's focus, keyboard and checked states. The rule also
    // identifies the active page in themes where the hover and selection fills are similar.
    private static Grid WorkspaceTab(ToggleButton tab)
    {
        tab.MinHeight = UiDensity.StandardControlHeight;
        tab.Padding = new Thickness(10, 4);
        tab.Margin = new Thickness(0, 3);
        tab.BorderThickness = new Thickness(0);
        tab.HorizontalAlignment = HorizontalAlignment.Stretch;
        tab.HorizontalContentAlignment = HorizontalAlignment.Center;
        tab.Styles.Add(new Style(s => s.OfType<ToggleButton>().Not(x => x.Class(":pointerover")).Not(x => x.Class(":pressed")))
        {
            Setters = { new Setter(BackgroundProperty, Brushes.Transparent) }
        });
        var rule = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        rule.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.TextAccent);
        void Update()
        {
            rule.IsVisible = tab.IsChecked == true;
            tab.FontWeight = rule.IsVisible ? FontWeight.SemiBold : FontWeight.Normal;
        }
        tab.IsCheckedChanged += (_, _) => Update();
        Update();
        return new Grid { MinHeight = PaneHeaderHeight - 1, Children = { tab, rule } };
    }

    private Control BuildWorkspaceStatus()
    {
        var tasks = WorkspaceCommand("ray-path-analysis", "任务", () => { });
        tasks.Content = MenuLabel("ray-path-analysis", "任务");
        QuietCommand(tasks);
        tasks.Flyout = new Flyout
        {
            Content = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    WorkspaceCommand("layout-3d", "准备布局光线", async () => await PrepareLayoutAsync()),
                    WorkspaceCommand("system-settings", "追迹设置", OpenTrace),
                    WorkspaceCommand("ray-path-analysis", "光线路径", OpenPaths)
                }
            }
        };
        var line = new Grid
        {
            Name = "nsc-status",
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,*,Auto"),
            ColumnSpacing = 10,
            Margin = new Thickness(12, 0, 6, 0),
            MinHeight = 34
        };
        Add(StatusItem("layout-3d", _scope), 0);
        Add(ToolbarDivider(), 1);
        Add(StatusItem("ray-database", _taskStatus), 2);
        Add(ToolbarDivider(), 3);
        Add(StatusItem("information-note", _summary), 4);
        Add(tasks, 5);
        void Add(Control item, int column) { Grid.SetColumn(item, column); line.Children.Add(item); }
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Children = { _evaluateOriginal, _exportOriginal } };
        var status = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = new StackPanel { Children = { actions, line } }
        };
        status.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Workspace);
        status.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return status;
    }

    private static Grid StatusItem(string icon, TextBlock label)
    {
        label.FontSize = DisplayTypography.BodySmall;
        label.VerticalAlignment = VerticalAlignment.Center;
        label.TextWrapping = TextWrapping.NoWrap;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        label.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        label.Bind(ToolTip.TipProperty, label.GetObservable(TextBlock.TextProperty));
        Grid.SetColumn(label, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 6, Children = { Glyph(icon, 16), label } };
    }

    private Border BuildInspectorHeader()
    {
        _propertyTitle.VerticalAlignment = VerticalAlignment.Center;
        _objectNumber.FontSize = DisplayTypography.BodySmall;
        _objectNumber.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        _propertyName.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        _propertyName.FontSize = DisplayTypography.BodySmall;
        var heading = new StackPanel { Spacing = 2, Margin = new Thickness(0, 8), Children = { _propertyTitle, _propertyName } };
        Grid.SetColumn(heading, 1);
        Grid.SetColumn(_objectNumber, 2);
        return PaneHeader("nsc-properties-header", new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 8,
            Margin = new Thickness(12, 0),
            Children = { _propertyIcon, heading, _objectNumber }
        });
    }

    private static DataGridTextColumn MeasurementColumn(string header, string property)
    {
        bool tilt = property.StartsWith("Tilt", StringComparison.Ordinal);
        string axis = property[^1].ToString();
        var group = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, FontSize = DisplayTypography.BodySmall };
        var caption = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { group, new TextBlock { Text = axis, HorizontalAlignment = HorizontalAlignment.Center } }
        };
        UiLocalization.BindLanguage(caption, () =>
        {
            group.Text = axis == "Y" ? UiLocalization.Text(tilt ? "倾角 (°)" : "位置 (mm)") : " ";
            AutomationProperties.SetName(caption, UiLocalization.Text(header));
            ToolTip.SetTip(caption, UiLocalization.Text(header));
        });
        return new MeasurementTextColumn(property) { Header = caption, Binding = TwoWay(property), Width = new DataGridLength(Math.Max(tilt ? 108 : 120, DisplayTypography.Scale(tilt ? 108 : 120))) };
    }

    // Only the display cell is formatted. The native editor, sorting and clipboard use the raw value.
    private sealed class MeasurementTextColumn(string property) : DataGridTextColumn
    {
        protected override Control GenerateElement(DataGridCell cell, object dataItem)
        {
            var text = new TextBlock
            {
                Margin = new Thickness(4, 0),
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Classes = { ProductFonts.NumericClass }
            };
            text.Bind(TextBlock.TextProperty, new Binding(property) { StringFormat = "{0:G8}", Mode = BindingMode.OneWay });
            text.Bind(ToolTip.TipProperty, new Binding(property) { StringFormat = "{0:R}", Mode = BindingMode.OneWay });
            return text;
        }
    }

    private Control BuildEmptyScene()
    {
        var title = new TextBlock { FontSize = DisplayTypography.SectionTitle, FontWeight = FontWeight.SemiBold, TextAlignment = TextAlignment.Center };
        UiLocalization.BindLanguage(title, () => title.Text = UiLocalization.Text("场景中还没有对象"));
        var add = new Button
        {
            Name = "nsc-add-first",
            Content = MenuLabel("action-add", "添加对象"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Flyout = _addObjectFlyout,
            Padding = new Thickness(14, 5),
            MinHeight = UiDensity.StandardControlHeight
        };
        add.Classes.Add("accent");
        UiLocalization.BindLanguage(add, () => AutomationProperties.SetName(add, UiLocalization.Text("添加对象")));
        _emptyScene.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        _emptyScene.Child = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Spacing = 12,
            Children = { Glyph("layout-3d", 48), title, add }
        };
        return _emptyScene;
    }

    private void UpdateSelectionCommands(ObjectRow? row)
    {
        var count = _selectedIds.Count;
        _copyCommand.IsEnabled = count == 1;
        _deleteCommand.IsEnabled = _apply.IsEnabled = _revert.IsEnabled = count > 0;
        if (_propertiesWindow is not null)
        {
            if (row is null) _propertyIcon.Child = Glyph("nonsequential-objects", 19);
            else
            {
                var style = ObjectStyle(row.Kind, row.Parameters);
                _propertyIcon.Child = CategoryIcon(style.Icon, style.ColorKey);
            }
        }
        _propertyName.IsVisible = row is not null && row.Name != UiLocalization.Text(row.KindName);
        _objectNumber.Text = row is null ? "" : UiLocalization.Format("对象 {0}", row.Number);
    }

    private static (string Icon, string ColorKey) ObjectStyle(NonSequentialObjectKind kind, NonSequentialObjectParameters parameters) => kind switch
    {
        _ when kind.IsSource() => ("sun", SceneObjectColors.Source),
        // Absorbing annuli and baffles can be built using the standard lens or plane geometry.
        NonSequentialObjectKind.StandardLens when parameters is StandardLensParameters { Behavior: NonSequentialSurfaceBehavior.Absorbing }
            => ("cylinder", SceneObjectColors.Structure),
        NonSequentialObjectKind.PlaneRectangle when parameters is PlaneRectangleParameters { Behavior: NonSequentialSurfaceBehavior.Absorbing }
            => ("box", SceneObjectColors.Structure),
        NonSequentialObjectKind.Null => ("axis-3d", SceneObjectColors.Reference),
        NonSequentialObjectKind.Mesh when parameters is MeshObjectParameters { Prism: not null } => ("optical-system", SceneObjectColors.Lens),
        NonSequentialObjectKind.DetectorRectangle or NonSequentialObjectKind.DetectorVolume => ("detector-view", SceneObjectColors.Detector),
        NonSequentialObjectKind.StandardLens or NonSequentialObjectKind.OpticalAssembly => ("optical-system", SceneObjectColors.Lens),
        NonSequentialObjectKind.LensArray or NonSequentialObjectKind.RectangularLensletArray => ("lens-library", SceneObjectColors.Lens),
        NonSequentialObjectKind.PlaneRectangle or NonSequentialObjectKind.ConicSurface or NonSequentialObjectKind.TorusSurface
            or NonSequentialObjectKind.CylindricalSurface or NonSequentialObjectKind.FreeformZ or NonSequentialObjectKind.MemsMirror
            => ("layers", SceneObjectColors.Surface),
        _ => ("box", SceneObjectColors.Structure)
    };

    private static Control CategoryIcon(string iconName, string color)
    {
        var tint = new Border { CornerRadius = new CornerRadius(5), Opacity = .13 };
        tint.BindThemeResource(Border.BackgroundProperty, color);
        var icon = new LocalIcon
        {
            Name = "nsc-category-icon",
            IconName = iconName,
            Width = 20,
            Height = 20,
            StrokeWidth = 2.2,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            UseStrokePalette = true
        };
        icon.BindThemeResource(LocalIcon.StrokeProperty, color);
        icon.BindThemeResource(LocalIcon.AccentStrokeProperty, ThemeResourceBindings.TextPrimary);
        return new Grid
        {
            Width = 24,
            Height = 24,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { tint, icon }
        };
    }

    private static Grid TreeHeader(NavigationNode node)
    {
        var row = node.Row;
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 6 };
        if (row is null) header.Children.Add(Glyph(node.Icon, 19));
        if (row is not null)
        {
            var style = ObjectStyle(row.Kind, row.Parameters);
            header.Children.Add(CategoryIcon(style.Icon, style.ColorKey));
            var number = new TextBlock
            {
                Text = row.ObjectNumber.ToString(System.Globalization.CultureInfo.InvariantCulture),
                MinWidth = 18,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = DisplayTypography.BodySmall,
                Classes = { ProductFonts.NumericClass }
            };
            number.BindThemeResource(TextBlock.ForegroundProperty, style.ColorKey);
            Grid.SetColumn(number, 1); header.Children.Add(number);
        }
        var title = UiLocalization.Preserve(new TextBlock
        {
            Text = row?.Name ?? node.Label,
            VerticalAlignment = VerticalAlignment.Center,
            FontWeight = node.Children.Count > 0 && row is null ? FontWeight.SemiBold : FontWeight.Normal,
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis
        });
        Grid.SetColumn(title, 2); header.Children.Add(title);
        if (row is { Enabled: false } or { Visible: false })
        {
            title.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
            var state = new TextBlock { FontSize = DisplayTypography.BodySmall, VerticalAlignment = VerticalAlignment.Center };
            state.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
            UiLocalization.BindLanguage(state, () => state.Text = UiLocalization.Text(row.Enabled ? "隐藏" : "不参与追迹"));
            Grid.SetColumn(state, 3); header.Children.Add(state);
        }
        var tooltip = UiLocalization.Preserve(new TextBlock { MaxWidth = 420, TextWrapping = TextWrapping.Wrap });
        tooltip.Text = row is null ? node.Label :
            $"{UiLocalization.Text(row.Parameters is MeshObjectParameters { Prism: not null } ? "棱镜" : KindLabel(row.Kind))} · {node.Label}";
        ToolTip.SetTip(header, tooltip);
        return header;
    }

    private static void StyleInspector(ScrollViewer scroll)
    {
        scroll.Styles.Add(new Style(s => s.OfType<ScrollBar>().Name("PART_VerticalScrollBar"))
        {
            Setters = { new Setter(WidthProperty, 10d), new Setter(MinWidthProperty, 10d) }
        });
        scroll.Styles.Add(new Style(s => s.OfType<Expander>().Template().OfType<ToggleButton>())
        {
            Setters =
            {
                new Setter(MinHeightProperty, UiDensity.StandardControlHeight),
                new Setter(PaddingProperty, new Thickness(10, 4)),
                new Setter(FontWeightProperty, FontWeight.SemiBold)
            }
        });
        scroll.Styles.Add(new Style(s => s.OfType<Expander>().Template().OfType<ToggleButton>()
            .Not(x => x.Class(":pointerover")).Not(x => x.Class(":pressed")))
        {
            Setters = { new Setter(BackgroundProperty, new DynamicResourceExtension(ThemeResourceBindings.TableHeader)) }
        });
    }
}

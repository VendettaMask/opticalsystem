using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Primitives;
using Vector3D = OpticalSystemDesign.Core.Backend.Vector3D;
using NonSequentialMeshCoatings = OpticalSystemDesign.Core.NonSequential.NonSequentialMeshCoatings;
using PrismQuadrilateral = OpticalSystemDesign.Core.NonSequential.PrismQuadrilateral;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using Prism = OpticalSystemDesign.Core.NonSequential.NonSequentialPrism;

namespace OpticalSystemDesign.App.Panels;

internal sealed class NonSequentialPrismWindow : Window
{
    public NonSequentialPrismWindow(INonSequentialDocumentService service, int? insertionIndex)
    {
        Name = "nsc-prism-window";
        Width = 850; Height = 536; MinWidth = 340; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UiLocalization.BindLanguage(this, () => Title = UiLocalization.Text("棱镜设计"));
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Surface);
        ThemeChrome.ApplyDialogDecoration(this);

        var editor = new NonSequentialPrismEditor(new(), creating: true);
        var add = new Button { Name = "nsc-prism-create", Content = "添加棱镜", MinWidth = 100, IsDefault = true };
        add.Classes.Add("accent");
        var cancel = new Button { Name = "nsc-prism-cancel", Content = "取消", MinWidth = 78 };
        cancel.Click += (_, _) => Close();
        var error = new TextBlock { Name = "nsc-prism-error", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        error.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextError);
        void Validate()
        {
            error.Text = "";
            add.IsEnabled = editor.IsValid;
        }
        editor.Edited += Validate;
        Validate();
        add.Click += (_, _) =>
        {
            try
            {
                Close((Guid?)service.AddPrisms(editor.Placements(), insertionIndex));
            }
            catch (Exception e) when (e is InvalidDataException or InvalidOperationException or ArgumentException
                or KeyNotFoundException or NotSupportedException or FormatException)
            {
                error.Text = UiLocalization.Text(e.Message);
            }
        };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { cancel, add } };
        DockPanel.SetDock(actions, Avalonia.Controls.Dock.Right);
        var footer = new DockPanel { Margin = new Thickness(0, 12, 0, 0), Children = { actions, error } };
        DockPanel.SetDock(footer, Avalonia.Controls.Dock.Bottom);
        Content = new DockPanel
        {
            Margin = new Thickness(18, 16),
            Children = { footer, new ScrollViewer { Content = editor, AllowAutoHide = false,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } }
        };
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape) { e.Handled = true; Close(); }
    }
}

internal sealed class NonSequentialPrismEditor : UserControl
{
    private static readonly string[] Presets =
        ["直角棱镜 · 45°", "直角棱镜 · 30°", "等边棱镜 · 60°", "道威棱镜", "自定义截面", "顶点截面 · 四边形", "双棱镜装配 · RTIR"];
    private readonly StackPanel _form = new() { Spacing = 8 };
    private readonly ComboBox _preset = new() { Name = "nsc-prism-preset" };
    private readonly TextBox _base = new() { Name = "nsc-prism-base" };
    private readonly TextBox _depth = new() { Name = "nsc-prism-depth" };
    private readonly TextBox _left = new() { Name = "nsc-prism-left" };
    private readonly TextBox _right = new() { Name = "nsc-prism-right" };
    private readonly TextBox _top = new() { Name = "nsc-prism-top" };
    private readonly TextBox _gap = new() { Name = "nsc-prism-gap", Text = "5" };
    private readonly TextBox _offset = new() { Name = "nsc-prism-offset", Text = "0" };
    private readonly TextBox _z = new() { Name = "nsc-prism-z", Text = "10" };
    private readonly TextBox[,] _points = new TextBox[4, 2];
    private readonly Button _flip = new() { Name = "nsc-prism-flip", Content = "左右翻转", Padding = new Thickness(8, 3) };
    private readonly NonSequentialPrismPreview _section = new();
    private readonly PrismFaceEditor _faces;
    private readonly TextBlock _measurement = new() { Name = "nsc-prism-size", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _warning = new() { Name = "nsc-prism-validation", TextWrapping = TextWrapping.Wrap };
    private readonly ToggleButton _two = new() { Name = "nsc-prism-2d", Content = "二维" };
    private readonly ToggleButton _three = new() { Name = "nsc-prism-3d", Content = "三维" };
    private readonly ToggleButton _detail = new() { Name = "nsc-prism-detail", Content = "间隙详图" };
    private readonly WrapPanel _camera = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap };
    private readonly bool _creating;
    private bool _sync;
    private PrismView _view;
    private bool Pair => _preset.SelectedIndex == 6;
    private bool Vertices => _preset.SelectedIndex == 5;
    public bool IsValid { get; private set; }
    public event Action? Edited;

    public NonSequentialPrismEditor(Prism initial, NonSequentialMeshCoatings? coatings = null, bool creating = false)
    {
        Name = "nsc-prism-editor";
        _creating = creating;
        _faces = new(initial, coatings);
        _preset.ItemsSource = _creating ? Presets : Presets[..6];
        _preset.ItemTemplate = new FuncDataTemplate<string>((text, _) =>
        {
            var label = new TextBlock { TextWrapping = TextWrapping.Wrap };
            UiLocalization.BindLanguage(label, () => label.Text = UiLocalization.Text(text ?? ""));
            return label;
        });
        AddRow("棱镜类型", _preset);
        var width = AddRow("底边 X (mm)", _base);
        AddRow("棱长 Y (mm)", _depth);
        var left = AddRow("左底角 (°)", _left);
        var right = AddRow("右底角 (°)", _right);
        var top = AddRow("顶边 (mm)", _top);
        var gap = AddRow("法向间隙 (μm)", _gap);
        var offset = AddRow("沿面偏移 (mm)", _offset);
        var polygon = VertexGrid(initial.Corners ?? PrismPlacement.Wedge);
        _form.Children.Add(polygon);
        AddRow("底面 Z (mm)", _z).IsVisible = _creating;
        AddRow("选中面", _faces.Selection);
        _base.Text = Number(initial.BaseWidth);
        _depth.Text = Number(initial.Depth);
        _left.Text = Number(initial.LeftAngle);
        _right.Text = Number(initial.RightAngle);
        _top.Text = Number(initial.TopWidth);
        _preset.SelectedIndex = initial.Corners is null ? Preset(initial) : 5;
        UiLocalization.BindLanguage(_top, () => ToolTip.SetTip(_top, UiLocalization.Text("顶边为 0 时生成三角形截面。")));

        void ShowFields()
        {
            width.IsVisible = left.IsVisible = right.IsVisible = top.IsVisible = !Pair && !Vertices;
            polygon.IsVisible = Vertices;
            gap.IsVisible = offset.IsVisible = _detail.IsVisible = Pair;
            _flip.IsVisible = !Pair;
            if (!Pair && _view == PrismView.Gap) _view = PrismView.Section;
        }
        ShowFields();
        var preview = CreatePreview();
        var layout = new Grid { ColumnDefinitions = new("*,0"), RowDefinitions = new("Auto,Auto"), RowSpacing = 12 };
        Grid.SetRow(preview, 1);
        layout.Children.Add(_form); layout.Children.Add(preview);
        SizeChanged += (_, e) =>
        {
            bool sideBySide = e.NewSize.Width >= 630;
            SetPreviewHeight(sideBySide);
            layout.ColumnDefinitions[0].Width = sideBySide ? new GridLength(310) : GridLength.Star;
            layout.ColumnDefinitions[1].Width = sideBySide ? GridLength.Star : new GridLength(0);
            layout.ColumnSpacing = sideBySide ? 16 : 0;
            layout.RowSpacing = sideBySide ? 0 : 12;
            Grid.SetRow(preview, sideBySide ? 0 : 1); Grid.SetColumn(preview, sideBySide ? 1 : 0);
        };
        Content = layout;

        var savedDepth = _depth.Text;
        var savedZ = _z.Text;
        bool previousPair = false;
        _preset.SelectionChanged += (_, _) =>
        {
            if (_sync || _preset.SelectedIndex < 0) return;
            _sync = true;
            if (previousPair != Pair)
            {
                if (Pair)
                {
                    savedDepth = _depth.Text; savedZ = _z.Text;
                    _depth.Text = "17.6"; _z.Text = "1.4";
                }
                else { _depth.Text = savedDepth; _z.Text = savedZ; }
                previousPair = Pair;
            }
            var index = _preset.SelectedIndex;
            if (index < 4)
            {
                _left.Text = index switch { 2 => "60", 3 => "45", _ => "90" };
                _right.Text = index switch { 1 => "30", 2 => "60", _ => "45" };
                _top.Text = index == 3 ? Number(double.TryParse(_base.Text, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var value) && value > 0 ? value / 2 : 10) : "0";
            }
            ShowFields();
            _section.Fit();
            _sync = false;
            RefreshSection();
        };
        foreach (var field in new[] { _base, _depth, _left, _right, _top, _gap, _offset, _z }.Concat(_points.Cast<TextBox>()))
            field.PropertyChanged += (_, e) =>
            {
                if (_sync || e.Property != TextBox.TextProperty) return;
                RefreshSection(field == _left || field == _right || field == _top);
            };
        _flip.Click += (_, _) => Flip();
        _faces.Changed += () => RefreshSection();
        _section.Picked += _faces.Select;
        UiLocalization.BindLanguage(this, () => RefreshSection());
    }

    private static int Preset(Prism p) => (p.LeftAngle, p.RightAngle, p.TopWidth) switch
    {
        (90, 45, 0) or (45, 90, 0) => 0,
        (90, 30, 0) or (30, 90, 0) => 1,
        (60, 60, 0) => 2,
        (45, 45, > 0) => 3,
        _ => 4
    };

    private void SetPreviewHeight(bool wide)
    {
        _section.MinHeight = !_creating ? 228 : !wide ? 180 : _camera.IsVisible ? 286 : 328;
    }

    private Grid VertexGrid(PrismQuadrilateral q)
    {
        var grid = new Grid { ColumnDefinitions = new("Auto,*,*"), RowDefinitions = new("Auto,Auto,Auto,Auto,Auto"),
            ColumnSpacing = 6, RowSpacing = 5 };
        void Place(Control control, int column, int row)
        {
            Grid.SetColumn(control, column); Grid.SetRow(control, row); grid.Children.Add(control);
        }
        Place(new TextBlock { Text = "X (mm)" }, 1, 0);
        Place(new TextBlock { Text = "Z (mm)" }, 2, 0);
        var points = new[] { q.A, q.B, q.C, q.D };
        for (var i = 0; i < 4; i++)
        {
            var letter = "ABCD"[i].ToString();
            Place(new TextBlock { Text = letter, VerticalAlignment = VerticalAlignment.Center }, 0, i + 1);
            for (var j = 0; j < 2; j++)
            {
                var axis = j == 0 ? "X" : "Z";
                var box = _points[i, j] = new TextBox { Name = $"nsc-prism-{letter}-{axis}", Text = Number(j == 0 ? points[i].X : points[i].Z) };
                AutomationProperties.SetName(box, $"{letter} · {axis} (mm)");
                Place(box, j + 1, i + 1);
            }
        }
        return grid;
    }

    private Control AddRow(string title, Control field)
    {
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        UiLocalization.BindLanguage(label, () =>
        {
            label.Text = UiLocalization.Text(title);
            AutomationProperties.SetName(field, label.Text);
        });
        field.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(field, 1);
        var row = new Grid { ColumnDefinitions = new("112,*"), ColumnSpacing = 8, Children = { label, field } };
        _form.Children.Add(row);
        return row;
    }

    private Control CreatePreview()
    {
        var controls = new WrapPanel();
        void Switch(ToggleButton button, PrismView view)
        {
            button.Click += (_, _) => { _view = view; RefreshSection(); };
            button.Margin = new Thickness(0, 0, 5, 4);
            controls.Children.Add(button);
        }
        Switch(_two, PrismView.Section);
        Switch(_three, PrismView.Model);
        Switch(_detail, PrismView.Gap);
        controls.Children.Add(_flip);
        var transparent = new CheckBox { Name = "nsc-prism-transparent", Content = "透明", IsChecked = true };
        transparent.IsCheckedChanged += (_, _) =>
        {
            _section.IsTransparent = transparent.IsChecked == true;
            _section.InvalidateVisual();
        };
        var pan = new ToggleButton { Name = "nsc-prism-pan", Content = "平移" };
        pan.IsCheckedChanged += (_, _) => _section.PanMode = pan.IsChecked == true;
        var zoom = new TextBlock { Name = "nsc-prism-zoom", Text = "100%", VerticalAlignment = VerticalAlignment.Center };
        _section.ZoomChanged += () => zoom.Text = $"{_section.Zoom * 100:0}%";
        Button Button(string name, string title, Action action)
        {
            var button = new Button { Name = name, Content = title, Padding = new Thickness(8, 4) };
            button.Click += (_, _) => action();
            return button;
        }
        foreach (var item in new Control[] { transparent, pan, Button("nsc-prism-minus", "−", () => _section.ZoomBy(1 / 1.2)),
            zoom, Button("nsc-prism-plus", "+", () => _section.ZoomBy(1.2)),
            Button("nsc-prism-fit", "适合窗口", () => { _section.Fit(); pan.IsChecked = false; }) })
        {
            item.Margin = new Thickness(3, 2);
            _camera.Children.Add(item);
        }
        _hint.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        _hint.FontSize = DisplayTypography.BodySmall;
        _warning.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextError);
        var details = new StackPanel { Spacing = 5, Children = { _camera, _measurement, _warning, _hint } };
        DockPanel.SetDock(controls, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(details, Avalonia.Controls.Dock.Bottom);
        var preview = new Border
        {
            Padding = new Thickness(12),
            BorderThickness = new Thickness(1),
            Child = new DockPanel { Children = { controls, details, _section } }
        };
        preview.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.SubtleSurface);
        preview.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return preview;
    }

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private static double Value(TextBox field) =>
        double.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)
            ? v : throw new InvalidDataException("请输入有效的棱镜尺寸和角度。");

    private void Flip()
    {
        if (!IsValid) return;
        _sync = true;
        if (Vertices)
        {
            var p = Read().Profile();
            var sum = p.Min(v => v.X) + p.Max(v => v.X);
            for (int i = 0; i < 4; i++)
            {
                var v = p[i ^ 1];
                _points[i, 0].Text = Number(sum - v.X);
                _points[i, 1].Text = Number(v.Z);
            }
            _faces.Flip(2, 4);
        }
        else
        {
            (_left.Text, _right.Text) = (_right.Text, _left.Text);
            _faces.Flip(2, 3);
        }
        _sync = false;
        RefreshSection();
    }

    private PrismPlacement[] Geometry()
    {
        var depth = Value(_depth);
        var z = _creating ? Value(_z) : 0;
        if (Pair) return PrismPlacement.Rtir(depth, Value(_gap), Value(_offset), z);
        Vector3D P(int i) => new(Value(_points[i, 0]), 0, Value(_points[i, 1]));
        var prism = Vertices ? new Prism(Depth: depth) { Corners = new(P(0), P(1), P(2), P(3)) }
            : new Prism(Value(_base), depth, Value(_left), Value(_right), Value(_top));
        return [new(prism, Z: z)];
    }

    public PrismPlacement[] Placements()
    {
        var parts = Geometry();
        foreach (var part in parts) part.Design.Profile();
        _faces.Configure(parts);
        return parts;
    }

    internal Control CreateMaterialFields() => _faces.CreateMaterialFields();
    public Prism Read() => Placements()[0].Design with { Interactions = _faces.Interactions };
    public NonSequentialMeshCoatings? ReadCoatings() => _faces.ReadCoatings();

    private void RefreshSection(bool matchPreset = false)
    {
        if (_sync) return;
        _sync = true;
        _two.IsChecked = _view == PrismView.Section;
        _three.IsChecked = _view == PrismView.Model;
        _detail.IsChecked = _view == PrismView.Gap;
        _camera.IsVisible = _view == PrismView.Model;
        SetPreviewHeight(Bounds.Width >= 630);
        try
        {
            var parts = Placements();
            if (!_creating) parts[0] = parts[0] with { Design = parts[0].Design with { Interactions = _faces.Interactions } };
            var p = parts[0].Design;
            var profile = p.Profile();
            if (matchPreset && !Pair && !Vertices) _preset.SelectedIndex = Preset(p);
            _flip.IsEnabled = Vertices || p.LeftAngle != p.RightAngle;
            _section.Present(parts, _faces.Current, _view, Pair ? Value(_gap) : 0);
            var height = profile.Max(v => v.Z) - profile.Min(v => v.Z);
            _measurement.Text = Pair
                ? UiLocalization.Format("法向间隙 {0} μm", Number(Value(_gap))) + "  ·  A3 ↔ B1"
                : UiLocalization.Format("高度 {0} mm", height.ToString("G6", CultureInfo.InvariantCulture))
                    + (Vertices || p.TopWidth > 0 ? "" : "  ·  " + UiLocalization.Format("顶角 {0}°",
                        (180 - p.LeftAngle - p.RightAngle).ToString("G6", CultureInfo.InvariantCulture)));
            _hint.Text = _view == PrismView.Gap ? UiLocalization.Text("沿配合面法向放大示意。")
                : _view == PrismView.Model ? UiLocalization.Text("拖动旋转，滚轮缩放，单击选面。")
                : Pair ? UiLocalization.Text("创建两块独立棱镜，A 底面中心 X = 3 mm，Y = −3.4 mm。")
                : Vertices ? UiLocalization.Text("顶点使用局部 XZ 坐标，沿 Y 轴对称拉伸。")
                : UiLocalization.Text("原点在底面中心，沿 Y 轴对称拉伸。");
            _warning.IsVisible = false;
            IsValid = true;
        }
        catch (InvalidDataException ex)
        {
            _section.Present([], default, _view, 0);
            _flip.IsEnabled = false;
            _hint.Text = _measurement.Text = "";
            _warning.IsVisible = true;
            _warning.Text = UiLocalization.Text(ex.Message);
            IsValid = false;
        }
        finally { _sync = false; }
        Edited?.Invoke();
    }
}

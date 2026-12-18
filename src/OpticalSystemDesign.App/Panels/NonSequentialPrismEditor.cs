using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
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
        Width = 720; Height = 422; MinWidth = 340; MinHeight = 300;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        UiLocalization.BindLanguage(this, () => Title = UiLocalization.Text("棱镜设计"));
        this.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Surface);
        ThemeChrome.ApplyDialogDecoration(this);

        var editor = new NonSequentialPrismEditor(new());
        var materials = service.GetMaterialNames();
        var material = UiLocalization.Preserve(new ComboBox
        {
            Name = "nsc-prism-material",
            ItemsSource = materials,
            SelectedItem = materials.FirstOrDefault(m => m.Equals("N-BK7", StringComparison.OrdinalIgnoreCase)),
            ItemTemplate = new FuncDataTemplate<string>((m, _) => UiLocalization.Preserve(new TextBlock { Text = m }))
        });
        var z = new TextBox { Name = "nsc-prism-z", Text = "10" };
        editor.AddRow("材料", material);
        editor.AddRow("底面 Z (mm)", z);

        var add = new Button { Name = "nsc-prism-create", Content = "添加棱镜", MinWidth = 100, IsDefault = true };
        add.Classes.Add("accent");
        var cancel = new Button { Name = "nsc-prism-cancel", Content = "取消", MinWidth = 78 };
        cancel.Click += (_, _) => Close();
        var error = new TextBlock { Name = "nsc-prism-error", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        error.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextError);
        void Validate()
        {
            error.Text = !editor.IsValid ? "" : !double.TryParse(z.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var position) ||
                !double.IsFinite(position) ? UiLocalization.Text("请输入有效的底面位置。") :
                material.SelectedItem is null ? UiLocalization.Text("请选择材料。") : "";
            add.IsEnabled = editor.IsValid && string.IsNullOrEmpty(error.Text);
        }
        editor.Edited += Validate;
        material.SelectionChanged += (_, _) => Validate();
        z.PropertyChanged += (_, e) => { if (e.Property == TextBox.TextProperty) Validate(); };
        Validate();
        add.Click += (_, _) =>
        {
            try
            {
                var position = double.Parse(z.Text ?? "", NumberStyles.Float, CultureInfo.InvariantCulture);
                Close(service.AddPrism(editor.Read(), (string)material.SelectedItem!, position, insertionIndex));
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
            Children = { footer, new ScrollViewer { Content = editor } }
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
        ["直角棱镜 · 45°", "直角棱镜 · 30°", "等边棱镜 · 60°", "道威棱镜", "自定义截面"];
    private readonly StackPanel _form = new() { Spacing = 8 };
    private readonly ComboBox _preset = new() { Name = "nsc-prism-preset", ItemsSource = Presets };
    private readonly TextBox _base = new() { Name = "nsc-prism-base" };
    private readonly TextBox _depth = new() { Name = "nsc-prism-depth" };
    private readonly TextBox _left = new() { Name = "nsc-prism-left" };
    private readonly TextBox _right = new() { Name = "nsc-prism-right" };
    private readonly TextBox _top = new() { Name = "nsc-prism-top" };
    private readonly Button _flip = new() { Name = "nsc-prism-flip", Content = "左右翻转", Padding = new Thickness(8, 3) };
    private readonly PrismSection _section = new() { Name = "nsc-prism-profile", MinHeight = 162 };
    private readonly TextBlock _measurement = new() { Name = "nsc-prism-size", TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _warning = new() { Name = "nsc-prism-validation", TextWrapping = TextWrapping.Wrap };
    private bool _sync;
    public bool IsValid { get; private set; }
    public event Action? Edited;

    public NonSequentialPrismEditor(Prism initial)
    {
        Name = "nsc-prism-editor";
        _preset.ItemTemplate = new FuncDataTemplate<string>((text, _) =>
        {
            var label = new TextBlock { TextWrapping = TextWrapping.Wrap };
            UiLocalization.BindLanguage(label, () => label.Text = UiLocalization.Text(text ?? ""));
            return label;
        });
        AddRow("棱镜类型", _preset);
        AddRow("底边 X (mm)", _base);
        AddRow("棱长 Y (mm)", _depth);
        AddRow("左底角 (°)", _left);
        AddRow("右底角 (°)", _right);
        AddRow("顶边 (mm)", _top);
        UiLocalization.BindLanguage(_top, () => ToolTip.SetTip(_top, UiLocalization.Text("顶边为 0 时生成三角形截面。")));

        _flip.Click += (_, _) =>
        {
            _sync = true;
            (_left.Text, _right.Text) = (_right.Text, _left.Text);
            _sync = false;
            RefreshSection();
        };
        DockPanel.SetDock(_flip, Avalonia.Controls.Dock.Right);
        var header = new DockPanel
        {
            Children =
            {
                _flip, new TextBlock { Text = "截面预览 · XZ", FontWeight = FontWeight.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap }
            }
        };
        var hint = new TextBlock
        {
            Text = "原点在底面中心，沿 Y 轴对称拉伸。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = DisplayTypography.BodySmall
        };
        hint.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        _warning.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextError);
        var details = new StackPanel { Spacing = 6, Children = { _measurement, _warning, hint } };
        DockPanel.SetDock(header, Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(details, Avalonia.Controls.Dock.Bottom);
        var preview = new Border
        {
            Padding = new Thickness(12),
            BorderThickness = new Thickness(1),
            Child = new DockPanel { Children = { header, details, _section } }
        };
        preview.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.SubtleSurface);
        preview.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        var layout = new Grid { ColumnDefinitions = new("*,0"), RowDefinitions = new("Auto,Auto"), RowSpacing = 12 };
        Grid.SetRow(preview, 1);
        layout.Children.Add(_form); layout.Children.Add(preview);
        SizeChanged += (_, e) =>
        {
            bool sideBySide = e.NewSize.Width >= 590;
            layout.ColumnDefinitions[0].Width = sideBySide ? new GridLength(320) : GridLength.Star;
            layout.ColumnDefinitions[1].Width = sideBySide ? GridLength.Star : new GridLength(0);
            layout.ColumnSpacing = sideBySide ? 16 : 0;
            layout.RowSpacing = sideBySide ? 0 : 12;
            Grid.SetRow(preview, sideBySide ? 0 : 1); Grid.SetColumn(preview, sideBySide ? 1 : 0);
        };
        Content = layout;
        _base.Text = Number(initial.BaseWidth);
        _depth.Text = Number(initial.Depth);
        _left.Text = Number(initial.LeftAngle);
        _right.Text = Number(initial.RightAngle);
        _top.Text = Number(initial.TopWidth);
        _preset.SelectionChanged += (_, _) =>
        {
            if (_sync || _preset.SelectedIndex is < 0 or 4) return;
            var index = _preset.SelectedIndex;
            _sync = true;
            _left.Text = index switch { 2 => "60", 3 => "45", _ => "90" };
            _right.Text = index switch { 1 => "30", 2 => "60", _ => "45" };
            _top.Text = index == 3 ? Number(double.TryParse(_base.Text, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var width) && width > 0 ? width / 2 : 10) : "0";
            _sync = false;
            RefreshSection();
        };
        foreach (var field in new[] { _base, _depth, _left, _right, _top })
            field.PropertyChanged += (_, e) => { if (!_sync && e.Property == TextBox.TextProperty) RefreshSection(); };
        UiLocalization.BindLanguage(this, RefreshSection);
    }

    internal void AddRow(string title, Control field)
    {
        var label = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        UiLocalization.BindLanguage(label, () =>
        {
            label.Text = UiLocalization.Text(title);
            AutomationProperties.SetName(field, label.Text);
        });
        field.HorizontalAlignment = HorizontalAlignment.Stretch;
        Grid.SetColumn(field, 1);
        _form.Children.Add(new Grid { ColumnDefinitions = new("110,*"), ColumnSpacing = 8, Children = { label, field } });
    }

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    public Prism Read()
    {
        static double Value(TextBox field) =>
            double.TryParse(field.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && double.IsFinite(v)
                ? v : throw new InvalidDataException("请输入有效的棱镜尺寸和角度。");
        return new(Value(_base), Value(_depth), Value(_left), Value(_right), Value(_top));
    }

    private void RefreshSection()
    {
        _sync = true;
        try
        {
            var p = Read();
            var profile = p.Profile();
            _preset.SelectedIndex = (p.LeftAngle, p.RightAngle, p.TopWidth) switch
            {
                (90, 45, 0) or (45, 90, 0) => 0,
                (90, 30, 0) or (30, 90, 0) => 1,
                (60, 60, 0) => 2,
                (45, 45, > 0) => 3,
                _ => 4
            };
            _flip.IsEnabled = p.LeftAngle != p.RightAngle;
            _section.ShowProfile(p);
            _measurement.Text = UiLocalization.Format("高度 {0} mm", profile[2].Z.ToString("G6", CultureInfo.InvariantCulture))
                + (p.TopWidth > 0 ? "" : "  ·  " + UiLocalization.Format("顶角 {0}°",
                    (180 - p.LeftAngle - p.RightAngle).ToString("G6", CultureInfo.InvariantCulture)));
            _warning.IsVisible = false;
            IsValid = true;
        }
        catch (InvalidDataException ex)
        {
            _section.ShowProfile(null);
            _flip.IsEnabled = false;
            _measurement.Text = "";
            _warning.IsVisible = true;
            _warning.Text = UiLocalization.Text(ex.Message);
            IsValid = false;
        }
        finally { _sync = false; }
        Edited?.Invoke();
    }

    private sealed class PrismSection : Control
    {
        private Prism? _design;
        private static readonly StyledProperty<IBrush?> InkProperty = AvaloniaProperty.Register<PrismSection, IBrush?>("Ink");
        static PrismSection() => AffectsRender<PrismSection>(InkProperty);
        public PrismSection() => this.BindThemeResource(InkProperty, ThemeResourceBindings.TextAccent);
        public void ShowProfile(Prism? design) { _design = design; InvalidateVisual(); }

        public override void Render(DrawingContext context)
        {
            if (_design is not { } p || GetValue(InkProperty) is not { } ink || Bounds.Width < 80) return;
            var profile = p.Profile();
            var x0 = profile.Min(v => v.X);
            var x1 = profile.Max(v => v.X);
            var h = profile[2].Z;
            var scale = Math.Min((Bounds.Width - 58) / (x1 - x0), (Bounds.Height - 58) / h);
            var cx = Bounds.Width / 2 - (x0 + x1) / 2 * scale;
            var bottom = (Bounds.Height + h * scale) / 2;
            var points = profile.Select(v => new Point(cx + v.X * scale, bottom - v.Z * scale)).ToArray();
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(points[0], true);
                foreach (var point in points.Skip(1)) path.LineTo(point);
                path.EndFigure(true);
            }
            using (context.PushOpacity(0.13)) context.DrawGeometry(ink, null, geometry);
            context.DrawGeometry(null, new Pen(ink, 1.8), geometry);
            context.DrawEllipse(ink, null, new Point(cx, bottom), 3, 3);
            void Label(string value, double x, double y)
            {
                var text = new FormattedText(value, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    DisplayTypography.Typeface(), DisplayTypography.BodySmall, ink);
                context.DrawText(text, new Point(Math.Clamp(x - text.Width / 2, 0, Math.Max(0, Bounds.Width - text.Width)), y - text.Height / 2));
            }
            if (p.BaseWidth * scale > 122)
            {
                Label($"{p.LeftAngle:G4}°", points[0].X, bottom + 15);
                Label($"{p.RightAngle:G4}°", points[1].X, bottom + 15);
            }
            Label($"{p.BaseWidth:G5} mm", cx, bottom + 15);
            if (p.TopWidth > 0) Label($"{p.TopWidth:G5} mm", (points[2].X + points[3].X) / 2, points[2].Y - 15);
        }
    }
}

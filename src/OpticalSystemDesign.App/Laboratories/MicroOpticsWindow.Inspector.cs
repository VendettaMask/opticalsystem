using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Services.UiLocalization;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class MicroOpticsWindow
{
    private readonly StackPanel _outline = new() { Margin = new(0, 9, 0, 7) };
    private readonly StackPanel _results = new() { Margin = new(0, 7) };
    private readonly StackPanel _editor = new() { Margin = new(7, 12, 7, 8), Spacing = 4 };
    private readonly Border _applyHost = new();
    private readonly List<Grid> _propertyRows = [];
    private bool _compactStudio;

    private void FitStudioHeight(double height)
    {
        bool compact = height is > 0 and < 880;
        if (_compactStudio == compact) return;
        _compactStudio = compact;
        _editor.Margin = compact ? new(6, 6, 6, 4) : new(7, 12, 7, 8);
        foreach (var row in _propertyRows) row.Margin = PropertyMargin;
        _outline.Margin = compact ? new(0, 4) : new(0, 9, 0, 7);
        BuildTree();
    }

    private Thickness PropertyMargin => _compactStudio ? new(1, 0) : new(4, 1);
    private readonly Dictionary<string, TextBox> _fields = [];
    private readonly HashSet<string> _collapsed = ["materials", "sweeps"];
    private readonly Dictionary<string, Border> _docks = [];
    private readonly Dictionary<string, GridLength> _hidden = [];
    private static readonly string[] Materials = ["TiO₂", "SiO₂", "Si", "Si₃N₄"];

    private void SetPanel(string key, bool visible)
    {
        var dock = _docks[key];
        if (dock.IsVisible == visible) return;
        dock.IsVisible = visible;
        if (key == "results")
        {
            var row = _sidebar.RowDefinitions[2];
            if (!visible) _hidden[key] = row.Height;
            row.Height = visible ? _hidden[key] : new GridLength(0);
            return;
        }
        var col = _panes.ColumnDefinitions[key == "tree" ? 0 : 4];
        if (!visible) _hidden[key] = col.Width;
        col.MinWidth = visible ? key == "tree" ? 166 : 230 : 0;
        col.Width = visible ? _hidden[key] : new GridLength(0);
    }

    private void RestorePanel(string key)
    {
        if (key == "results") SetPanel("tree", true);
        SetPanel(key, true);
    }

    private static LocalIcon Symbol(string key, double size)
    {
        var icon = new LocalIcon
        {
            IconName = IconFor(key),
            Width = size,
            Height = size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        icon.BindThemeResource(LocalIcon.StrokeProperty, key is "down" or "right" or "close" or "pin"
            ? ThemeResourceBindings.TextSecondary : ThemeResourceBindings.TextAccent);
        return icon;
    }

    private Border Dock(string caption, StackPanel body, string id)
    {
        var title = Caption(caption, 14, true);
        title.Margin = new(10, 0, 0, 0);
        var tools = new StackPanel { Orientation = Orientation.Horizontal };
        if (id != "results")
        {
            var pin = Flat("pin-" + id, "固定宽度", Symbol("pin", 15), () =>
            {
                var col = _panes.ColumnDefinitions[id == "tree" ? 0 : 4];
                col.Width = col.Width.IsStar ? new GridLength(col.ActualWidth) :
                    new GridLength(id == "tree" ? 17 : 19.5, GridUnitType.Star);
            });
            pin.Width = 28;
            ToolTip.SetTip(pin, Text("固定宽度"));
            tools.Children.Add(pin);
        }
        var close = Flat("hide-" + id, "关闭", Symbol("close", 16),
            () => SetPanel(id, false));
        close.Width = 27;
        tools.Children.Add(close);
        var header = Frame(Pair(title, tools, "*,Auto"), new(0, 0, 0, 1));
        header.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.SubtleSurface);
        var scroll = new ScrollViewer
        {
            Content = body,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        if (id != "properties") return _docks[id] = LaboratoryPresentation.Card(Rows("32,*", header, scroll));
        DockPanel.SetDock(_applyHost, Avalonia.Controls.Dock.Bottom);
        var editor = new DockPanel { VerticalAlignment = VerticalAlignment.Top, Children = { _applyHost, scroll } };
        return _docks[id] = LaboratoryPresentation.Card(Rows("32,*", header, editor));
    }

    private void SelectNode(string key, int index, bool center = true)
    {
        _selection = key; _object = index;
        if (key == "object" && index >= 0 && center)
        {
            var item = _scene.Structures[index];
            _column = item.CountX / 2; _row = item.CountY / 2;
        }
        BuildTree();
        BuildInspector();
        if (key is "transmission" or "reflection" or "monitor" && _resultPage != 3) SelectOutput(3);
        foreach (var v in _views)
            v.ShowScene(_scene, key == "object" ? index : key == "base" ? -1 : -2, _column, _row);
    }

    private void BuildTree()
    {
        _outline.Children.Clear();
        _results.Children.Clear();
        void Item(string id, string name, string icon, int level, Action choose,
            bool selected = false, bool group = false, bool results = false, string? reason = null)
        {
            var icons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = _compactStudio ? 7 : 12,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(5, 0, 0, 0)
            };
            if (group) icons.Children.Add(Symbol(_collapsed.Contains(id) ? "right" : "down", 14));
            icons.Children.Add(Symbol(icon, 18));
            var label = Caption(name, 13, selected);
            if (selected) label.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.SelectionForeground);
            var panel = Pair(icons, label, "Auto,*");
            panel.ColumnSpacing = _compactStudio ? 7 : 12;
            var btn = Flat("node-" + id, name, panel, choose, selected ? ThemeResourceBindings.SelectionBackground : null);
            btn.Height = _compactStudio ? 26 : 30;
            btn.Margin = new Thickness(level * (_compactStudio ? 23 : 30) + 3, 0, 2, 0);
            ToolTip.SetTip(btn, Text(name));
            if (reason != null) { ControlAvailability.Set(btn, false, Text(reason)); panel.Opacity = .62; }
            (results ? _results : _outline).Children.Add(btn);
        }
        bool Group(string id, string name, string icon, int depth = 0)
        {
            Item(id, name, icon, depth, () =>
            {
                if (!_collapsed.Add(id)) _collapsed.Remove(id);
                BuildTree();
            }, group: true);
            return !_collapsed.Contains(id);
        }
        void Leaf(string id, string name, string icon, int index = -1)
        {
            int n = index;
            Item(index >= 0 ? "obj-" + index : id, name, icon, 2, () =>
            {
                RestorePanel("properties");
                SelectNode(id, n >= 0 ? n : _object);
                SelectView(0);
            }, id == _selection && (n < 0 || n == _object));
        }
        if (Group("root", _scene.Name, "box"))
        {
            if (Group("structures", "结构", "open", 1))
            {
                if (_scene.Finite?.IncludeSubstrate != false)
                    Leaf("base", _scene.BaseMaterial == NanoMaterial.Silica ? "石英基底" : "基底", "base");
                for (int i = 0; i < _scene.Structures.Length; i++)
                {
                    var obj = _scene.Structures[i];
                    Leaf("object", obj.Name, obj.Shape == NanoShape.Box ? "box" : "cylinder", i);
                }
            }
            if (Group("materials", "材料", "materials", 1))
                foreach (var material in _scene.Structures.Select(o => o.Material).Append(_scene.BaseMaterial).Distinct())
                    Item("mat-" + (int)material, Materials[(int)material], "materials", 2, () => SelectNode("materials", _object));
            if (Group("sources", "光源", "source", 1)) Leaf("source", _scene.Finite == null ? "平面波" : "电偶极子", "source");
            if (Group("domain", "仿真区域", "region", 1))
            {
                Leaf("region", "求解设置", "box");
                Leaf("mesh", _scene.Finite == null ? "局部网格" : "网格", "mesh");
            }
            if (Group("monitors", "监视器", "monitor", 1))
            {
                if (_scene.Finite == null)
                {
                    Leaf("transmission", "透射率", "transmission");
                    Leaf("reflection", "反射率", "reflection");
                }
                Leaf("field", "场监视器", "field");
            }
            if (_scene.Finite == null && Group("sweeps", "参数扫描", "scan", 1))
                Item("grating-sweep", "一维二元光栅", "source", 2, () => { ShowGrating(true); _gratingTabs.SelectedIndex = 1; });
        }
        if (_scene.Finite == null)
        {
            Item("spectrum", "光谱分析", "chart", 1, () => SelectOutput(0), results: true);
            Item("angles", "角度探测", "monitor", 1, () => SelectOutput(3), results: true);
        }
        else if (_finiteField?.Trace != null)
            Item("trace", "时域探针", "chart", 1, () => SelectOutput(4), results: true);
        Item("near", "近场分布", "field-map", 1, () => SelectView(1), results: true,
            reason: CanShowField ? null : "请在监视器中启用场监视器，选择 FDTD 后运行。");
    }

    private static string FiniteSummary(NanoFinitePlan plan) =>
        $"{plan.Nx} × {plan.Ny} × {plan.Nz} · {plan.Cells:N0} {Text("网格单元")}" + Environment.NewLine +
        $"{plan.ObjectCount} {Text("阵列实体")} · {plan.Mesh.Steps:N0} {Text("时间步")}";

    private static string FiniteError(string message) =>
        string.Join(Environment.NewLine, message.Split('\n').Select(s => Text(s)));

    private void TryChange(Action change)
    {
        try { change(); }
        catch (InvalidDataException e) { Report(e.Message); }
    }

    private void BuildInspector()
    {
        _fields.Clear();
        _applyHost.Child = null;
        _editor.Children.Clear();
        _propertyRows.Clear();
        var m = _scene;
        var obj = _object >= 0 && _object < m.Structures.Length ? m.Structures[_object] : null;
        var target = _editor;
        void Section(string name)
        {
            var icon = name switch
            {
                "几何参数" => "ruler",
                "阵列设置" => "grid-3x3",
                "位置" => "axis-3d",
                "基底" => "layers",
                "材料库" => "materials-library",
                "平面波" or "电偶极子" => "source-analysis",
                "局部网格" or "网格" => "grid-2x2",
                "监视器" => "detector-view",
                _ => "square-dashed"
            };
            target = new StackPanel { Spacing = 3 };
            _editor.Children.Add(SystemPropertiesPanel.Section(Text(name), icon, target, expanded: true));
        }
        void Field(string name, Control value, bool unit = false, string suffix = "nm")
        {
            value.HorizontalAlignment = HorizontalAlignment.Stretch;
            value.VerticalAlignment = VerticalAlignment.Center;
            value.MinWidth = 0; value.MinHeight = 26; value.Height = 29;
            var control = unit ? Pair(value, Caption(suffix, 12), suffix == "°" ? "*,15" : "*,32") : value;
            var row = Pair(Caption(name), control, target == _editor ? "30*,70*" :
                _selection == "region" || suffix == "°" ? "48*,52*" : "36*,64*");
            _propertyRows.Add(row);
            row.Margin = PropertyMargin;
            target.Children.Add(row);
        }
        void Box(string id, string label, object value, bool unit = true, string suffix = "nm")
        {
            var edit = new TextBox
            {
                Name = "nano-" + id,
                Text = Convert.ToString(value, CultureInfo.InvariantCulture),
                FontSize = DisplayTypography.Body,
                Padding = new Thickness(8, 1),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            AutomationProperties.SetName(edit, Text(label));
            edit.KeyDown += (_, e) => { if (e.Key == Key.Enter) { ApplyEdits(); e.Handled = true; } };
            _fields[id] = edit;
            if (id is "nx" or "ny")
            {
                Button StepButton(int delta)
                {
                    var glyph = Caption(delta > 0 ? "▲" : "▼", 9);
                    glyph.HorizontalAlignment = HorizontalAlignment.Center;
                    return Flat(id + (delta > 0 ? "-up" : "-down"), label, glyph, () =>
                    {
                        if (int.TryParse(edit.Text, out int count))
                            edit.Text = Math.Clamp((long)count + delta, 1, 100).ToString(CultureInfo.InvariantCulture);
                    });
                }
                var steps = Rows("*,*", StepButton(1), StepButton(-1));
                steps.Width = 22; steps.HorizontalAlignment = HorizontalAlignment.Right;
                steps.Margin = new Thickness(1, 2);
                edit.Padding = new Thickness(8, 1, 24, 1);
                Field(label, new Grid { Children = { edit, steps } });
            }
            else Field(label, edit, unit, suffix);
        }
        double Read(string key)
        {
            var box = _fields[key];
            if ((!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                && !double.TryParse(box.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out number)) || !double.IsFinite(number))
                throw new InvalidDataException(AutomationProperties.GetName(box) + " · " + Text("请输入有效数值。"));
            return number;
        }
        int Count(string key)
        {
            var v = Read(key);
            if (v < 1 || v > 100 || Math.Truncate(v) != v) throw new InvalidDataException("每个方向的数量须为 1 到 100。");
            return (int)v;
        }
        var choice = new ComboBox
        {
            Name = "nano-material",
            ItemsSource = Materials,
            Padding = new Thickness(8, 1),
            VerticalContentAlignment = VerticalAlignment.Center,
            SelectedIndex = (int)(obj?.Material ?? m.BaseMaterial)
        };
        _readInspector = null;
        if (_selection == "object" && obj != null)
        {
            Box("name", "名称", Text(obj.Name), false);
            Field("材料", choice);
            Section("几何参数");
            if (obj.Shape == NanoShape.Cylinder) Box("radius", "半径", obj.Radius);
            else { Box("width", "X 宽度", obj.Width); Box("length", "Y 长度", obj.Length); }
            Box("height", "高度", obj.Height);
            Box("px", "X 周期", obj.PitchX); Box("py", "Y 周期", obj.PitchY);
            Section("阵列设置");
            Box("nx", "X 数量", obj.CountX, false); Box("ny", "Y 数量", obj.CountY, false);
            Section("位置");
            Box("x", "X", obj.X); Box("y", "Y", obj.Y); Box("z", "Z", obj.Z);
            _readInspector = () => m.Replace(_object, obj with
            {
                Name = _fields["name"].Text == Text(obj.Name) ? obj.Name : _fields["name"].Text?.Trim() ?? "",
                Material = (NanoMaterial)choice.SelectedIndex,
                Radius = obj.Shape == NanoShape.Cylinder ? Read("radius") : obj.Radius,
                Width = obj.Shape == NanoShape.Box ? Read("width") : obj.Width,
                Length = obj.Shape == NanoShape.Box ? Read("length") : obj.Length,
                Height = Read("height"),
                PitchX = Read("px"),
                PitchY = Read("py"),
                CountX = Count("nx"),
                CountY = Count("ny"),
                X = Read("x"),
                Y = Read("y"),
                Z = Read("z")
            });
        }
        else if (_selection == "base")
        {
            choice.SelectedIndex = (int)m.BaseMaterial;
            Field("材料", choice);
            Section("基底");
            Box("width", "X 宽度", m.BaseX); Box("length", "Y 长度", m.BaseY); Box("thickness", "厚度", m.Thickness);
            _readInspector = () => m with
            {
                BaseX = Read("width"),
                BaseY = Read("length"),
                Thickness = Read("thickness"),
                BaseMaterial = (NanoMaterial)choice.SelectedIndex
            };
        }
        else if (_selection == "materials")
        {
            Section("材料库");
            foreach (string mat in Materials) Field(mat, Caption((_scene.Structures.Count(s => Materials[(int)s.Material] == mat)
                + (Materials[(int)m.BaseMaterial] == mat ? 1 : 0)).ToString(), 15));
            var info = Label("右侧数字为引用该材料的结构数。选择结构可更改材料。");
            info.Margin = new(15); target.Children.Add(info);
        }
        else
        {
            void Detector(string id, string label, NanoDetector detector)
            {
                Section(label);
                Box(id + "-tilt", "探测倾角", detector.TiltDegrees, suffix: "°");
                Box(id + "-azimuth", "方位角 φ", detector.AzimuthDegrees, suffix: "°");
                Box(id + "-half", "接收半角", detector.HalfAngleDegrees, suffix: "°");
            }
            NanoDetector ReadDetector(string id) =>
                new(Read(id + "-tilt"), Read(id + "-azimuth"), Read(id + "-half"));
            string help = "XY 无限周期。阵列数量和基底宽度仅影响预览。网格、边距、光源和监视面高度用于 FDTD。";
            switch (_selection)
            {
                case "source" when m.Finite is { } finiteSource:
                {
                    var d = finiteSource.Dipole;
                    Section("电偶极子");
                    var axis = new ComboBox
                    {
                        Name = "nano-dipole-axis", ItemsSource = new[] { "Ex", "Ey", "Ez" },
                        SelectedIndex = (int)d.Axis, Padding = new Thickness(6, 1)
                    };
                    AutomationProperties.SetName(axis, Text("偶极方向"));
                    Field("偶极方向", axis);
                    Box("wavelength", "中心波长", m.Wavelength);
                    Box("pulse-width", "脉冲宽度", m.GaussianWidthFs ?? 500 / 299.792458, true, "fs");
                    Section("位置");
                    Box("dipole-x", "X", d.XNm);
                    Box("dipole-y", "Y", d.YNm);
                    Box("dipole-z", "Z", d.ZNm);
                    _readInspector = () => m with
                    {
                        Wavelength = Read("wavelength"),
                        GaussianWidthFs = Read("pulse-width"),
                        Finite = finiteSource with
                        {
                            Dipole = new((NanoFieldComponent)axis.SelectedIndex,
                                Read("dipole-x"), Read("dipole-y"), Read("dipole-z"))
                        }
                    };
                    help = "高斯脉冲点电流，单位幅度。原点为仿真盒中心，位于基底上表面。";
                    break;
                }
                case "region" when m.Finite is { } finite:
                {
                    Section("有限器件");
                    Box("size-x", "区域 X", finite.SizeXNm);
                    Box("size-y", "区域 Y", finite.SizeYNm);
                    Box("size-z", "区域 Z", finite.SizeZNm);
                    var substrate = new CheckBox
                    {
                        Name = "nano-finite-base", IsChecked = finite.IncludeSubstrate,
                        Content = Text("包含有限基底"), Margin = PropertyMargin
                    };
                    target.Children.Add(substrate);
                    Box("time-fs", "光源结束后 (fs)", m.TimeWindowFs, false);
                    Section("六面吸收层");
                    var options = m.Pml ?? new NanoPmlOptions(16 * m.MeshStep);
                    Box("pml-thickness", "PML 厚度", options.ThicknessNm);
                    Box("pml-reflection", "渐近反射系数", options.AsymptoticReflection, false);
                    Box("pml-stretch", "平均拉伸", options.MeanStretch, false);
                    _readInspector = () => m with
                    {
                        Finite = finite with
                        {
                            SizeXNm = Read("size-x"), SizeYNm = Read("size-y"), SizeZNm = Read("size-z"),
                            IncludeSubstrate = substrate.IsChecked == true
                        },
                        TimeWindowFs = Read("time-fs"),
                        Pml = new(Read("pml-thickness"), Read("pml-reflection"), Read("pml-stretch"))
                    };
                    var estimate = Label("");
                    estimate.Name = "nano-finite-preview";
                    estimate.Margin = new(15, 5);
                    target.Children.Add(estimate);
                    void PreviewDomain()
                    {
                        if (_selection != "region" || _scene != m) return;
                        try { estimate.Text = FiniteSummary(NanoFiniteSolver.Plan(_readInspector())); }
                        catch (InvalidDataException e) { estimate.Text = FiniteError(e.Message); }
                    }
                    foreach (var edit in _fields.Values) edit.TextChanged += (_, _) => PreviewDomain();
                    substrate.IsCheckedChanged += (_, _) => PreviewDomain();
                    PreviewDomain();
                    help = "区域含六面 PML，各轴向上取偶数格。按实际阵列数量和坐标计算，重叠处后列结构优先。";
                    break;
                }
                case "source":
                    Section("平面波"); Box("wavelength", "波长", m.Wavelength); Box("source-z", "Z", m.SourceZ);
                    Box("incidence", "入射角 θ", m.IncidenceDegrees, suffix: "°");
                    Box("azimuth", "方位角 φ", m.AzimuthDegrees, suffix: "°");
                    var pulse = new CheckBox
                    {
                        Name = "nano-custom-pulse", Content = Text("自定义 FDTD 脉冲"),
                        IsChecked = m.GaussianWidthFs.HasValue, Margin = PropertyMargin
                    };
                    target.Children.Add(pulse);
                    string initialWidth;
                    try { initialWidth = (m.GaussianWidthFs ?? NanoSpectrumSolver.PlanMesh(m).GaussianWidthFs).ToString("R", CultureInfo.InvariantCulture); }
                    catch (InvalidDataException) { initialWidth = ""; }
                    Box("pulse-width", "脉冲宽度", initialWidth, true, "fs");
                    var widthRow = _propertyRows[^1];
                    var widthNote = Label("自定义时采用 Meep 高斯源的时间宽度，截止系数为 6。仿真区域中的时长从脉冲结束后起算。脉冲越宽，频带越窄。");
                    widthNote.Margin = new(15, 5);
                    target.Children.Add(widthNote);
                    void TogglePulse() => widthRow.IsVisible = widthNote.IsVisible = pulse.IsChecked == true;
                    pulse.IsCheckedChanged += (_, _) => TogglePulse();
                    TogglePulse();
                    help = "θ 从 −Z 起算，负角指向相反方位。φ 从 +X 转向 +Y。RCWA 和 FDTD 在全波段保持入射方向。FDTD 在大角度下耗时更长。";
                    _readInspector = () => m with
                    {
                        Wavelength = Read("wavelength"),
                        SourceZ = Read("source-z"),
                        GaussianWidthFs = pulse.IsChecked == true ? Read("pulse-width") : null,
                        IncidenceDegrees = Read("incidence"),
                        AzimuthDegrees = Read("azimuth")
                    };
                    break;
                case "monitor":
                case "transmission":
                case "reflection":
                    bool transmit = _selection != "reflection", reflect = _selection != "transmission";
                    if (transmit) Detector("t", "透射探测器", m.TransmittedDetector);
                    if (reflect)
                    {
                        Detector("r", "反射探测器", m.ReflectedDetector);
                        Box("monitor-z", "监视面 Z", m.MonitorZ);
                    }
                    help = "透射从 −Z、反射从 +Z 起算。φ 从 +X 转向 +Y。仅接收半角内的传播级次。倾角 0°、半角 90° 接收整个半球。";
                    _readInspector = () => m with
                    {
                        TransmittedDetector = transmit ? ReadDetector("t") : m.TransmittedDetector,
                        ReflectedDetector = reflect ? ReadDetector("r") : m.ReflectedDetector,
                        MonitorZ = reflect ? Read("monitor-z") : m.MonitorZ
                    };
                    break;
                case "field":
                    Section("监视器");
                    var enabled = new CheckBox
                    {
                        Name = "nano-record-field", Content = Text("记录电磁场"),
                        IsChecked = m.FieldMonitor != null, IsEnabled = m.Finite == null, Margin = PropertyMargin
                    };
                    target.Children.Add(enabled);
                    double initialNm = m.Precision?.FirstNm ?? m.BlochBand?.FirstNm ??
                        Math.Round(Math.Clamp(m.Wavelength, NanoSpectrumSolver.FirstNm, NanoSpectrumSolver.LastNm));
                    var setup = m.FieldMonitor ?? new NanoFieldMonitor(NanoFieldPlane.XZ, 0, NanoFieldComponent.Ex, initialNm);
                    ComboBox SelectField(string id, string title, string[] choices, int current)
                    {
                        var combo = new ComboBox
                        {
                            Name = "nano-field-" + id, ItemsSource = choices, SelectedIndex = current,
                            Padding = new Thickness(6, 1), VerticalContentAlignment = VerticalAlignment.Center
                        };
                        AutomationProperties.SetName(combo, Text(title));
                        Field(title, combo);
                        return combo;
                    }
                    var plane = SelectField("plane", "截面", ["XZ", "YZ", "XY"], (int)setup.Plane);
                    Box("field-offset", "截面位置", setup.OffsetNm);
                    var component = SelectField("component", "场分量", Enum.GetNames<NanoFieldComponent>(), (int)setup.Component);
                    var polarization = SelectField("polarization", "入射偏振", ["p", "s"], setup.IsS ? 1 : 0);
                    if (m.Finite != null) _propertyRows[^1].IsVisible = false;
                    Box("field-wavelength", "波长", setup.WavelengthNm);
                    var probe = new CheckBox
                    {
                        Name = "nano-record-probe", Content = Text("记录时域探针"),
                        IsChecked = setup.Probe != null, Margin = PropertyMargin
                    };
                    target.Children.Add(probe);
                    ToolTip.SetTip(probe, Text("按每个时间步记录同一分量与偏振的单点场。坐标以基底上表面中心为原点。"));
                    var position = setup.Probe ?? new NanoTimeProbe(0, 0, 0);
                    Box("probe-x", "探针 X", position.XNm);
                    Box("probe-y", "探针 Y", position.YNm);
                    Box("probe-z", "探针 Z", position.ZNm);
                    Box("probe-window", "衰减窗口", position.WindowFs, true, "fs");
                    var pointRows = _propertyRows.TakeLast(4).ToArray();
                    void EnableFields()
                    {
                        bool on = enabled.IsChecked == true;
                        plane.IsEnabled = component.IsEnabled = polarization.IsEnabled = on;
                        _fields["field-offset"].IsEnabled = _fields["field-wavelength"].IsEnabled = on;
                        probe.IsEnabled = on;
                        foreach (var row in pointRows) row.IsVisible = on && probe.IsChecked == true;
                    }
                    enabled.IsCheckedChanged += (_, _) => EnableFields();
                    probe.IsCheckedChanged += (_, _) => EnableFields();
                    EnableFields();
                    help = m.Finite != null ? "记录电偶极子激发的总场。采样波长和光源中心波长可分别设置。" : "XZ、YZ、XY 截面位置分别为 Y、X、Z 坐标。波长须选仿真采样点。运行时查看瞬时场，结束后查看该波长的复数场。";
                    _readInspector = () => m with
                    {
                        FieldMonitor = enabled.IsChecked != true ? null :
                            new((NanoFieldPlane)plane.SelectedIndex, Read("field-offset"),
                                (NanoFieldComponent)component.SelectedIndex, Read("field-wavelength"), polarization.SelectedIndex == 1)
                            {
                                Probe = probe.IsChecked == true
                                    ? new(Read("probe-x"), Read("probe-y"), Read("probe-z"), Read("probe-window")) : null
                            }
                    };
                    break;
                case "mesh":
                    Section(m.Finite == null ? "局部网格" : "网格");
                    var autoMesh = new CheckBox
                    {
                        Name = "nano-auto-mesh",
                        Content = Text("自动细化网格"),
                        Margin = PropertyMargin,
                        IsChecked = m.AutoMesh
                    };
                    target.Children.Add(autoMesh);
                    Box("step", "网格间距", m.MeshStep);
                    var subpixel = new CheckBox
                    {
                        Name = "nano-subpixel",
                        Content = Text("亚网格材料边界"),
                        Margin = PropertyMargin,
                        IsChecked = m.SubpixelInterfaces
                    };
                    var checkMesh = new CheckBox
                    {
                        Name = "nano-check-mesh",
                        Content = Text("双网格收敛核验"),
                        Margin = PropertyMargin,
                        IsChecked = m.CheckMesh || m.Precision != null,
                        IsEnabled = m.Precision == null
                    };
                    ToolTip.SetTip(subpixel, Text("按网格内材料占比计算色散响应。关闭后使用原始点采样。"));
                    ToolTip.SetTip(checkMesh, Text("运行两次 FDTD，逐偏振比较透射和反射功率，允许差值为 1 个百分点。"));
                    target.Children.Add(subpixel);
                    target.Children.Add(checkMesh);
                    if (m.Finite != null)
                    {
                        autoMesh.IsVisible = subpixel.IsVisible = checkMesh.IsVisible = false;
                        help = "有限器件使用各向等距网格，基底和阵列按实际尺寸采样。";
                    }
                    var step = _fields["step"];
                    var preview = Label("");
                    preview.Name = "nano-mesh-preview";
                    preview.Margin = new(15, 5);
                    target.Children.Add(preview);
                    NanoScene ReadMesh() => m with
                    {
                        MeshStep = Read("step"),
                        AutoMesh = autoMesh.IsChecked == true,
                        SubpixelInterfaces = subpixel.IsChecked == true,
                        CheckMesh = m.Precision != null ? m.CheckMesh : checkMesh.IsChecked == true
                    };
                    void UpdatePreview()
                    {
                        if (!_fields.TryGetValue("step", out var current) || current != step) return;
                        try
                        {
                            var mesh = NanoSpectrumSolver.PlanMesh(ReadMesh());
                            string spacing = $"X {mesh.Dx:G5}   Y {mesh.Dy:G5}   Z {mesh.Step:G5}";
                            preview.Text = string.Join(Environment.NewLine, Text("实际间距") + " (nm)", spacing,
                                $"{Text("PML 厚度")} {mesh.PmlThicknessNm:G5} nm",
                                $"{Text("脉冲宽度")} {mesh.GaussianWidthFs:G6} fs");
                            if (m.Finite != null) preview.Text += Environment.NewLine + FiniteSummary(NanoFiniteSolver.Plan(ReadMesh()));
                            if (mesh.CoarseStep is double coarse)
                                preview.Text += Environment.NewLine + string.Format(Text("双网格 Z {0} → {1} nm"),
                                    coarse.ToString("G5"), mesh.Step.ToString("G5"));
                            if (mesh.Limited)
                                preview.Text = string.Join(Environment.NewLine, preview.Text,
                                    Text("受计算量限制，未达到目标间距。"), $"{mesh.Target:G4} nm");
                        }
                        catch (InvalidDataException e) { preview.Text = FiniteError(e.Message); }
                    }
                    step.TextChanged += (_, _) => UpdatePreview();
                    autoMesh.IsCheckedChanged += (_, _) => UpdatePreview();
                    subpixel.IsCheckedChanged += (_, _) => UpdatePreview();
                    checkMesh.IsCheckedChanged += (_, _) => UpdatePreview();
                    UpdatePreview();
                    help = "自动模式将输入值作为间距上限，按材料和结构尺寸细化。关闭后按指定的 Z 间距计算，X、Y 方向适配周期。";
                    _readInspector = ReadMesh;
                    break;
                case "region":
                    var precision = new CheckBox
                    {
                        Name = "nano-precision",
                        Content = Text("局部精度核验"),
                        Margin = PropertyMargin,
                        IsChecked = m.Precision != null
                    };
                    target.Children.Add(precision);
                    var centre = Math.Round(Math.Clamp(m.Wavelength, NanoSpectrumSolver.FirstNm, NanoSpectrumSolver.LastNm), 3);
                    Box("precision-first", "核验起点", m.Precision?.FirstNm ?? centre);
                    Box("precision-last", "核验终点", m.Precision?.LastNm ?? centre);
                    Box("precision-step", "波长步长", m.Precision?.StepNm ?? .25);
                    Box("precision-order", "核验最高阶", m.Precision?.HighestOrder ?? (m.MaxFourierOrder == 25 ? 25 : 9), false);
                    var normals = new CheckBox
                    {
                        Name = "nano-circular-normals",
                        Content = Text("RCWA 圆柱法向分解"),
                        Margin = PropertyMargin,
                        IsChecked = m.Precision?.CircularNormals == true
                    };
                    ToolTip.SetTip(normals, Text("圆柱法向分解需要单根圆柱，直径须小于两个周期。"));
                    target.Children.Add(normals);
                    var precisionHelp = Label("最多 25 点。RCWA 对比三档阶数，FDTD 逐波长核验双网格。未通过点只保留原值。");
                    precisionHelp.Margin = new(15, 5);
                    target.Children.Add(precisionHelp);
                    Section("RCWA"); Box("order", "傅里叶阶数", m.FourierOrder, false);
                    var range = Label(m.MaxFourierOrder == 25 ? "一维光栅可选 1–25 阶。" : "可选 1–5 阶。");
                    range.Margin = new(15, 5);
                    target.Children.Add(range);
                    var s4 = m.RcwaOptions;
                    var forms = new ComboBox
                    {
                        Name = "nano-s4-form", ItemsSource = Enum.GetValues<NanoS4Form>().Select(S4FormName).ToArray(),
                        SelectedIndex = (int)s4.Form, Padding = new Thickness(6, 1),
                        HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 0, Height = 29,
                        VerticalContentAlignment = VerticalAlignment.Center
                    };
                    var formRow = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto"), Margin = PropertyMargin };
                    Avalonia.Automation.AutomationProperties.SetName(forms, Text("S4 分解"));
                    formRow.Children.Add(Caption("S4 分解"));
                    Grid.SetRow(forms, 1);
                    formRow.Children.Add(forms);
                    _propertyRows.Add(formRow);
                    target.Children.Add(formRow);
                    var circular = new CheckBox
                    {
                        Name = "nano-s4-circular", Content = Text("圆形傅里叶截断"),
                        Margin = PropertyMargin, IsChecked = s4.Circular,
                        IsEnabled = m.MaxFourierOrder != 25 && m.Structures.Length != 0
                    };
                    target.Children.Add(circular);
                    Box("s4-resolution", "S4 分辨率", s4.Resolution, false);
                    var lanczos = new CheckBox
                    {
                        Name = "nano-s4-lanczos", Content = Text("Lanczos 平滑"),
                        Margin = PropertyMargin, IsChecked = s4.Lanczos
                    };
                    target.Children.Add(lanczos);
                    Box("s4-width", "平滑宽度", s4.Width, false);
                    Box("s4-power", "平滑幂次", s4.Power, false);
                    bool syncing = false;
                    void ToggleS4()
                    {
                        if (syncing || forms.SelectedIndex < 0) return;
                        syncing = true;
                        var selected = new NanoS4Options((NanoS4Form)forms.SelectedIndex);
                        normals.IsChecked = normals.IsEnabled && selected.Form == NanoS4Form.Normal;
                        _fields["s4-resolution"].IsEnabled = selected.HasGrid;
                        lanczos.IsEnabled = selected.SupportsLanczos;
                        if (!lanczos.IsEnabled) lanczos.IsChecked = false;
                        _fields["s4-width"].IsEnabled = _fields["s4-power"].IsEnabled = lanczos.IsChecked == true;
                        syncing = false;
                    }
                    forms.SelectionChanged += (_, _) => ToggleS4();
                    normals.IsCheckedChanged += (_, _) =>
                    {
                        if (!syncing && normals.IsEnabled && normals.IsVisible)
                            forms.SelectedIndex = (int)(normals.IsChecked == true ? NanoS4Form.Normal : NanoS4Form.Closed);
                    };
                    lanczos.IsCheckedChanged += (_, _) => ToggleS4();
                    Section("FDTD"); Box("margin", "边距", m.Margin);
                    Box("time-fs", m.GaussianWidthFs.HasValue ? "光源结束后 (fs)" : "时长 (fs)", m.TimeWindowFs, false);
                    var customPml = new CheckBox
                    {
                        Name = "nano-custom-pml",
                        Content = Text("自定义 Z 向 PML"),
                        Margin = PropertyMargin,
                        IsChecked = m.Pml != null
                    };
                    target.Children.Add(customPml);
                    double InitialThickness()
                    {
                        try { return NanoSpectrumSolver.PlanMesh(m).PmlThicknessNm; }
                        catch (InvalidDataException) { return 16 * m.MeshStep; }
                    }
                    var pml = m.Pml ?? new NanoPmlOptions(InitialThickness());
                    int firstRow = _propertyRows.Count;
                    Box("pml-thickness", "PML 厚度", pml.ThicknessNm);
                    Box("pml-reflection", "渐近反射系数", pml.AsymptoticReflection, false);
                    Box("pml-stretch", "平均拉伸", pml.MeanStretch, false);
                    var pmlRows = _propertyRows.Skip(firstRow).ToArray();
                    void TogglePml()
                    {
                        foreach (var row in pmlRows) row.IsVisible = customPml.IsChecked == true;
                    }
                    customPml.IsCheckedChanged += (_, _) => TogglePml();
                    TogglePml();
                    var bloch = new CheckBox
                    {
                        Name = "nano-bloch",
                        Content = Text("指定 Bloch FDTD 波段"),
                        Margin = PropertyMargin,
                        IsChecked = m.BlochBand != null
                    };
                    target.Children.Add(bloch);
                    var extend = new CheckBox
                    {
                        Name = "nano-bloch-extend",
                        Content = Text("未收敛时自动延长时窗"),
                        Margin = PropertyMargin,
                        IsChecked = m.BlochBand?.AutoExtend ?? true
                    };
                    target.Children.Add(extend);
                    int nm = (int)Math.Round(Math.Clamp(m.Wavelength, NanoSpectrumSolver.FirstNm, NanoSpectrumSolver.LastNm));
                    Box("bloch-first", "起始波长", m.BlochBand?.FirstNm ?? nm);
                    Box("bloch-last", "终止波长", m.BlochBand?.LastNm ?? nm);
                    var first = _fields["bloch-first"];
                    var last = _fields["bloch-last"];
                    void ToggleBand()
                    {
                        bool local = precision.IsChecked == true;
                        foreach (var key in new[] { "precision-first", "precision-last", "precision-step", "precision-order" })
                            _fields[key].IsEnabled = local;
                        precisionHelp.IsVisible = local;
                        normals.IsVisible = local;
                        normals.IsEnabled = NanoPrecisionBand.SupportsCircularNormals(m);
                        ToggleS4();
                        range.IsVisible = !local;
                        _fields["order"].IsEnabled = bloch.IsEnabled = !local;
                        first.IsEnabled = last.IsEnabled = extend.IsEnabled = !local && bloch.IsChecked == true;
                    }
                    precision.IsCheckedChanged += (_, _) => ToggleBand();
                    bloch.IsCheckedChanged += (_, _) => ToggleBand();
                    ToggleBand();
                    help = "默认计算 450–750 nm。斜入射或启用亚网格时逐点计算 301 个波长，耗时较长。指定波段后，起止相同可只算一点，每个偏振可自动延长至初始时长的 6 倍。";
                    _readInspector = () =>
                    {
                        bool local = precision.IsChecked == true;
                        double highest = local ? Read("precision-order") : 9;
                        if (highest != Math.Truncate(highest) || highest is < 3 or > 25)
                            throw new InvalidDataException("核验最高阶数须为 3 到 25 的整数。");
                        double order = local ? m.FourierOrder : Read("order");
                        if (order < 1 || order > m.MaxFourierOrder || order != Math.Truncate(order))
                            throw new InvalidDataException(m.MaxFourierOrder == 25
                                ? "一维光栅的 RCWA 傅里叶阶数须为 1 到 25。" : "RCWA 傅里叶阶数须为 1 到 5。");
                        int S4Integer(string key)
                        {
                            var x = Read(key);
                            if (x != Math.Truncate(x) || x < 1 || x > int.MaxValue)
                                throw new InvalidDataException("请检查 S4 分解选项、分辨率和 Lanczos 参数。");
                            return (int)x;
                        }
                        var selected = new NanoS4Options((NanoS4Form)forms.SelectedIndex,
                            _fields["s4-resolution"].IsEnabled ? S4Integer("s4-resolution") : 8,
                            lanczos.IsChecked == true, lanczos.IsChecked == true ? Read("s4-width") : 1,
                            lanczos.IsChecked == true ? S4Integer("s4-power") : 1,
                            circular.IsEnabled && circular.IsChecked == true);
                        bool legacyNormals = local && normals.IsEnabled && selected == new NanoS4Options(NanoS4Form.Normal);
                        int Wavelength(string id)
                        {
                            var value = Read(id);
                            if (value != Math.Truncate(value) || value is < NanoSpectrumSolver.FirstNm or > NanoSpectrumSolver.LastNm)
                                throw new InvalidDataException("Bloch FDTD 波段须为 450–750 nm 内的递增整数，单点可填相同波长。");
                            return (int)value;
                        }
                        return m with
                        {
                            FourierOrder = (int)order,
                            Margin = Read("margin"),
                            TimeWindowFs = Read("time-fs"),
                            Pml = customPml.IsChecked == true
                                ? new(Read("pml-thickness"), Read("pml-reflection"), Read("pml-stretch")) : null,
                            Precision = local ? new(Read("precision-first"), Read("precision-last"), Read("precision-step"), (int)highest)
                            { CircularNormals = legacyNormals } : null,
                            S4 = legacyNormals || selected == new NanoS4Options() ? null : selected,
                            Solver = !local && bloch.IsChecked == true && m.BlochBand == null ? NanoSolver.Fdtd : m.Solver,
                            BlochBand = local ? m.BlochBand : bloch.IsChecked == true
                                ? new(Wavelength("bloch-first"), Wavelength("bloch-last"), extend.IsChecked == true) : null
                        };
                    };
                    break;
                default:
                    Section("监视器"); Box("monitor-z", "监视面 Z", m.MonitorZ);
                    _readInspector = () => m with { MonitorZ = Read("monitor-z") }; break;
            }
            var note = Label(help);
            note.Margin = new(15, 5); target.Children.Add(note);
            if (m.Finite == null && _selection is ("source" or "transmission" or "reflection" or "monitor"))
            {
                var angles = new Button
                {
                    ContentTemplate = LocalIconLabel.Template("detector-view"),
                    Name = "nano-show-angles",
                    Content = Text("角度探测"),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new(0, 5)
                };
                angles.Click += (_, _) => SelectOutput(3);
                target.Children.Add(angles);
            }
        }
        if (_readInspector == null) return;
        var apply = new Button
        {
            ContentTemplate = LocalIconLabel.Template("action-accept"),
            Name = "nano-apply",
            Content = Text("应用"),
            Classes = { "accent" },
            HorizontalAlignment = HorizontalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            MinWidth = 108,
            MinHeight = 32,
            Margin = new(0, 12, 0, 9),
            FontSize = DisplayTypography.Body
        };
        apply.Click += (_, _) => ApplyEdits();
        _applyHost.Child = apply;
    }
}

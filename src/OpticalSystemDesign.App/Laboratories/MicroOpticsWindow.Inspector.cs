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
    private ComboBox? _operationChoice;

    private static NanoVertex[] ParseVertices(string? text)
    {
        var pairs = (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return pairs.Select(pair =>
        {
            var xy = pair.Split(',');
            if (xy.Length != 2 || !double.TryParse(xy[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ||
                !double.TryParse(xy[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y))
                throw new InvalidDataException("顶点请用 X,Y 表示，点与点之间用空格或换行分隔。");
            return new NanoVertex(x,y);
        }).ToArray();
    }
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
                    Leaf("object", obj.Name, obj.Shape is NanoShape.Box or NanoShape.Prism or NanoShape.Voxels ? "box" : "cylinder", i);
                }
            }
            if (Group("materials", "材料", "materials", 1))
                foreach (var material in _scene.Structures.Select(o => o.Material).Append(_scene.BaseMaterial).Distinct())
                    Item("mat-" + (int)material, Materials[(int)material], "materials", 2, () => SelectNode("materials", _object));
            if (Group("sources", "光源", "source", 1))
                Leaf("source", _scene.Finite == null ? "平面波" :
                    _scene.Finite.AdditionalSources is { } extraSources ? $"{Text("光源")} × {extraSources.Length + 1}" :
                    _scene.Finite.Source?.Beam != null ? "高斯光束" :
                    _scene.Finite.Source?.VacuumMode == true ? "真空零级模式源 (+Z)" :
                    _scene.Finite.Source?.Dimensions switch
                {
                    1 => "线源", 2 => "面源", 3 => "体源",
                    _ => _scene.Finite.Dipole.IsMagnetic ? "磁偶极子" : "电偶极子"
                }, "source");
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
                Leaf("field", _scene.AdditionalMonitors is { } extraMonitors ?
                    $"{Text("场监视器")} × {extraMonitors.Length + 1}" : "场监视器", "field");
            }
            if (_scene.Finite == null && Group("sweeps", "参数扫描", "scan", 1))
                Item("grating-sweep", "一维二元光栅", "source", 2, () => { ShowGrating(true); _gratingTabs.SelectedIndex = 1; });
        }
        if (_scene.Finite == null)
        {
            Item("spectrum", "光谱分析", "chart", 1, () => SelectOutput(0), results: true);
            Item("angles", "角度探测", "monitor", 1, () => SelectOutput(3), results: true);
        }
        else if (_timePlot.Trace != null)
            Item("trace", "时域探针", "chart", 1, () => SelectOutput(4), results: true);
        Item("near", "近场分布", "field-map", 1, () => SelectView(1), results: true,
            reason: CanShowField ? null : "请在监视器中启用场监视器，选择 FDTD 后运行。");
    }

    private static string FiniteSummary(NanoFinitePlan plan, bool steady) =>
        $"{plan.Nx} × {plan.Ny} × {plan.Nz} · {plan.Cells:N0} {Text("网格单元")}" + Environment.NewLine +
        $"{plan.ObjectCount} {Text("阵列实体")} · {plan.Mesh.Steps:N0} {Text(steady ? "迭代上限" : "时间步")}" +
        (plan.Refinement is { } fine ? Environment.NewLine +
            $"{plan.Mesh.Step:G5} → {fine.Mesh.Step:G5} nm · {fine.Cells:N0} {Text("网格单元")} · {fine.Mesh.Steps:N0} {Text(steady ? "迭代上限" : "时间步")}" : "");

    private static string FiniteError(string message) =>
        string.Join(Environment.NewLine, message.Split('\n').Select(s => Text(s)));

    private void TryChange(Action change)
    {
        try { change(); }
        catch (InvalidDataException e) { Report(e.Message); }
    }

    private int _sourceIndex, _monitorIndex;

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
                "平面波" or "光源" or "源分布" => "source-analysis",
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
        (CheckBox Enabled, TextBox Editor) Parameters<T>(string id, string title, T? input, T example) where T : class
        {
            var toggle = new CheckBox { Name = "nano-" + id, Content = Text(title), IsChecked = input != null,
                Margin = PropertyMargin };
            var editor = new TextBox
            {
                Name = "nano-" + id + "-json", Text = NanoSceneFile.FormatParameters(input ?? example),
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, FontSize = 13, Height = 220,
                HorizontalAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Top,
                Margin = PropertyMargin, IsVisible = input != null
            };
            AutomationProperties.SetName(editor, Text(title) + " JSON");
            toggle.IsCheckedChanged += (_, _) => editor.IsVisible = toggle.IsChecked == true;
            target.Children.Add(toggle);
            target.Children.Add(editor);
            return (toggle,editor);
        }
        void Entries(bool sources, string[] labels, int selected)
        {
            string id = sources ? "source" : "monitor";
            string node = sources ? "source" : "field";
            var list = new ComboBox
            {
                Name = $"nano-{id}-list", ItemsSource = labels, SelectedIndex = selected,
                HorizontalAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(5, 1)
            };
            Field(sources ? "光源" : "监视器", list);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = PropertyMargin };
            void Change(int delta, int index)
            {
                if (_closed || IsRunning || !ReferenceEquals(_scene, m) || _selection != node) return;
                TryChange(() =>
                {
                    var next = delta < 0 ? m : _readInspector!.Invoke();
                    if (sources)
                    {
                        var items = next.Finite!.Sources(next).ToList();
                        if (delta < 0) items.RemoveAt(selected);
                        if (delta > 0) items.Add(items[selected]);
                        next = next.WithSources(items);
                        _sourceIndex = Math.Min(index, items.Count - 1);
                    }
                    else
                    {
                        var items = next.Monitors.ToList();
                        if (delta < 0) items.RemoveAt(selected);
                        if (delta > 0 && items.Count > 0) items.Add(items[selected]);
                        next = next.WithMonitors(items);
                        _monitorIndex = Math.Max(0, Math.Min(index, items.Count - 1));
                    }
                    if (!ReferenceEquals(next, m)) Commit(next, _object);
                    SelectNode(node, _object);
                });
                if (ReferenceEquals(_scene, m) && list.SelectedIndex != selected && TopLevel.GetTopLevel(list) != null)
                    list.SelectedIndex = selected;
            }
            list.SelectionChanged += (_, _) =>
            {
                if (list.SelectedIndex >= 0 && list.SelectedIndex != selected) Change(0, list.SelectedIndex);
            };
            void ButtonFor(string suffix, string title, bool on, int delta)
            {
                var button = new Button { Name = $"nano-{id}-{suffix}", Content = Text(title), IsEnabled = on };
                button.Click += (_, _) => Change(delta, delta > 0 ? labels.Length : selected);
                actions.Children.Add(button);
            }
            ButtonFor("add", "复制并添加", labels.Length < 16, 1);
            ButtonFor("remove", "删除", labels.Length > 1, -1);
            target.Children.Add(actions);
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
        _operationChoice = null;
        _readInspector = null;
        if (_selection == "object" && obj != null)
        {
            Box("name", "名称", Text(obj.Name), false);
            Field("材料", choice);
            if (m.Finite != null)
            {
                _operationChoice = new ComboBox
                {
                    Name = "nano-operation", ItemsSource = new[] { Text("并集"), Text("差集"), Text("交集") },
                    SelectedIndex = (int)obj.Operation, Padding = new Thickness(6, 1)
                };
                Field("布尔运算", _operationChoice);
                // Keep reordering and removal in the same undo history as geometry edits.
                var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = PropertyMargin };
                void Arrange(string id, string label, int delta)
                {
                    int index = _object, destination = index + delta;
                    var button = new Button
                    {
                        Name = "nano-" + id, Content = Text(label),
                        IsEnabled = destination >= 0 && destination < m.Structures.Length
                    };
                    button.Click += (_, _) => TryChange(() =>
                    {
                        if (IsRunning || _scene != m) return;
                        var current = delta == 0 ? m : _readInspector!.Invoke();
                        var items = current.Structures.ToList();
                        var selected = items[index];
                        items.RemoveAt(index);
                        if (delta != 0) items.Insert(destination, selected);
                        Commit(current.WithStructures(items.ToArray()), Math.Min(destination, items.Count - 1));
                    });
                    buttons.Children.Add(button);
                }
                Arrange("move-up", "上移", -1);
                Arrange("move-down", "下移", 1);
                Arrange("remove-shape", "删除", 0);
                target.Children.Add(buttons);
                var order = Label("按结构树从上到下运算。差集扣除当前结构，交集保留已有材料。");
                order.Margin = PropertyMargin;
                target.Children.Add(order);
            }
            Section("几何参数");
            if (obj.Radial)
            {
                Box("radius", obj.TopRadius != null ? "底面半径" : "半径", obj.Radius);
                if (obj.TopRadius is double top) Box("radius2", "顶面半径", top);
                if (obj.WedgeDegrees is double angle)
                {
                    Box("wedge-start", "起始角", obj.WedgeStartDegrees, suffix: "°");
                    Box("wedge-angle", "扇形角", angle, suffix: "°");
                }
            }
            else if (obj.Vertices is { } vertices)
            {
                var edit = new TextBox
                {
                    Name = "nano-vertices", AcceptsReturn = true, Height = 116, Margin = PropertyMargin,
                    Text = string.Join(Environment.NewLine, vertices.Select(v => FormattableString.Invariant($"{v.X:R},{v.Y:R}")))
                };
                AutomationProperties.SetName(edit, Text("局部顶点 X,Y (nm)"));
                target.Children.Add(Label("局部顶点 X,Y (nm)"));
                target.Children.Add(edit);
                _fields["vertices"] = edit;
            }
            else { Box("width", "X 宽度", obj.Width); Box("length", "Y 长度", obj.Length); }
            if (obj.VoxelMask is { } mask)
            {
                var edit = new TextBox
                {
                    Name = "nano-voxel-mask", Text = mask, AcceptsReturn = true, Height = 140, Margin = PropertyMargin
                };
                AutomationProperties.SetName(edit, Text("三维体素"));
                target.Children.Add(Label("从下向上输入各层，层间空一行。1 为实体，0 为空位。"));
                target.Children.Add(edit);
                _fields["voxel-mask"] = edit;
            }
            Box("height", "高度", obj.Height);
            Box("px", "X 周期", obj.PitchX); Box("py", "Y 周期", obj.PitchY);
            Section("阵列设置");
            Box("nx", "X 数量", obj.CountX, false); Box("ny", "Y 数量", obj.CountY, false);
            Section("位置");
            Box("x", "X", obj.X); Box("y", "Y", obj.Y); Box("z", "Z", obj.Z);
            NanoVertex[]? ReadVertices()
            {
                if (obj.Vertices == null) return null;
                var parsed = ParseVertices(_fields["vertices"].Text);
                return parsed.SequenceEqual(obj.Vertices) ? obj.Vertices : parsed;
            }
            _readInspector = () => m.Replace(_object, obj with
            {
                Name = _fields["name"].Text == Text(obj.Name) ? obj.Name : _fields["name"].Text?.Trim() ?? "",
                Material = (NanoMaterial)choice.SelectedIndex,
                Radius = obj.Radial ? Read("radius") : obj.Radius,
                TopRadius = obj.TopRadius == null ? null : Read("radius2"),
                WedgeStartDegrees = obj.WedgeDegrees == null ? 0 : Read("wedge-start"),
                WedgeDegrees = obj.WedgeDegrees == null ? null : Read("wedge-angle"),
                Operation = _operationChoice == null ? obj.Operation : (NanoOperation)_operationChoice.SelectedIndex,
                Vertices = ReadVertices(),
                VoxelMask = obj.VoxelMask == null ? null : _fields["voxel-mask"].Text?.ReplaceLineEndings("\n"),
                Width = obj.Shape is NanoShape.Box or NanoShape.Ellipsoid or NanoShape.Voxels ? Read("width") : obj.Width,
                Length = obj.Shape is NanoShape.Box or NanoShape.Ellipsoid or NanoShape.Voxels ? Read("length") : obj.Length,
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
                + (m.Finite?.IncludeSubstrate != false && Materials[(int)m.BaseMaterial] == mat ? 1 : 0)).ToString(), 15));
            var info = Label("右侧数字为引用该材料的结构数。选择结构可更改材料。");
            info.Margin = new(15); target.Children.Add(info);
            if (m.Finite is { } finite)
            {
                Section("电磁介质");
                var material = m.Structures.FirstOrDefault()?.Material ?? m.BaseMaterial;
                var template = new NanoMeepMedium(material, NanoTensor.Isotropic(2.25), NanoTensor.Isotropic(1),
                    [new(NanoPoleKind.Lorentz,2.3,.2,NanoTensor.Isotropic(.2))],[]);
                var media = Parameters<NanoMeepMedium[]>("media","自定义介质参数",finite.Media,[template]);
                var hint = Label("按材料名称覆盖。频率与阻尼单位为 1/μm，张量分量按 XYZ 坐标填写。");
                hint.Margin = PropertyMargin;
                target.Children.Add(hint);
                Box("random-seed","噪声种子",finite.RandomSeed?.ToString(CultureInfo.InvariantCulture) ?? "",false);
                Section("非线性材料");
                var chi = finite.Nonlinearity ?? new NanoNonlinearity(m.BaseMaterial, 0, 0, 0, 0);
                choice.SelectedIndex = (int)chi.Material;
                Field("材料", choice);
                Box("echi2", "E χ²", chi.EChi2, false);
                Box("echi3", "E χ³", chi.EChi3, false);
                Box("hchi2", "H χ²", chi.HChi2, false);
                Box("hchi3", "H χ³", chi.HChi3, false);
                _readInspector = () =>
                {
                    var n = new NanoNonlinearity((NanoMaterial)choice.SelectedIndex, Read("echi2"), Read("echi3"),
                        Read("hchi2"), Read("hchi3"));
                    bool custom = media.Enabled.IsChecked == true;
                    uint? seed = null;
                    if (custom && !string.IsNullOrWhiteSpace(_fields["random-seed"].Text))
                        seed = uint.TryParse(_fields["random-seed"].Text, out uint x) ? x :
                            throw new InvalidDataException("噪声种子须为 0 到 4294967295 的整数。");
                    return m with { Finite = finite with {
                        Media = custom ? NanoSceneFile.ReadParameters<NanoMeepMedium[]>(media.Editor.Text) : null,
                        RandomSeed = seed, Nonlinearity =
                        n is { EChi2: 0, EChi3: 0, HChi2: 0, HChi3: 0 } ? null : n } };
                };
            }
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
                    var sources = finiteSource.Sources(m).ToArray();
                    int selected = _sourceIndex = Math.Clamp(_sourceIndex, 0, sources.Length - 1);
                    var source = sources[selected];
                    var d = source.Dipole;
                    var profile = source.Profile ?? new NanoSourceProfile();
                    Section("光源");
                    Entries(true, sources.Select((s, i) => $"{i+1} · {s.Dipole.Axis} · {s.WavelengthNm:G6} nm").ToArray(), selected);
                    var axis = new ComboBox
                    {
                        Name = "nano-dipole-axis", ItemsSource = Enum.GetNames<NanoFieldComponent>(),
                        SelectedIndex = (int)d.Axis, Padding = new Thickness(6, 1)
                    };
                    AutomationProperties.SetName(axis, Text("偶极方向"));
                    Field("偶极方向", axis);
                    var waveform = new ComboBox
                    {
                        Name = "nano-waveform", ItemsSource = new[] { Text("高斯脉冲"), Text("连续波"), Text("自定义电流") },
                        SelectedIndex = profile.Current != null ? 2 : profile.EndFs == null ? 0 : 1, Padding = new Thickness(6, 1)
                    };
                    Field("波形", waveform);
                    Box("wavelength", "中心波长", source.WavelengthNm);
                    Box("pulse-width", "脉冲宽度", source.GaussianWidthFs ?? 500 / 299.792458, true, "fs");
                    var gaussianRow = _propertyRows[^1];
                    Section("位置");
                    Box("dipole-x", "X", d.XNm);
                    Box("dipole-y", "Y", d.YNm);
                    Box("dipole-z", "Z", d.ZNm);
                    Section("源分布");
                    var eigenmode = new CheckBox { Name = "nano-mode-source", Content = Text("真空零级模式源 (+Z)"),
                        Margin = PropertyMargin, IsChecked = profile.VacuumMode };
                    target.Children.Add(eigenmode);
                    Box("extent-x", "X 宽度", profile.SizeXNm);
                    Box("extent-y", "Y 长度", profile.SizeYNm);
                    Box("extent-z", "高度", profile.SizeZNm);
                    Box("amplitude", "振幅", profile.Amplitude, false);
                    Box("cw-end", "结束时间", profile.EndFs ?? 8, true, "fs");
                    Box("cw-ramp", "过渡宽度", profile.RampFs, true, "fs");
                    var cwRows = _propertyRows.TakeLast(2).ToArray();
                    var current = Parameters("current","自定义电流",profile.Current,
                        new NanoCurrentSamples(Math.Min(.4*m.MeshStep,8)/(2*299.792458),[0,1,.8,-.5,0]));
                    current.Enabled.IsVisible = false;
                    Section("空间分布");
                    var beam = Parameters("beam","高斯光束",profile.Beam,
                        new NanoGaussianBeam(new(0,0,50),new(0,0,1),80,new(1,0,0)));
                    var amplitudes = Parameters("amplitudes","复振幅数组",profile.Amplitudes,
                        new NanoSourceArray(2,2,1,[1,new(.5,.25),new(.5,-.25),1]));
                    void ShowWaveform()
                    {
                        gaussianRow.IsVisible = waveform.SelectedIndex == 0;
                        current.Editor.IsVisible = waveform.SelectedIndex == 2;
                        foreach (var row in cwRows) row.IsVisible = waveform.SelectedIndex == 1;
                    }
                    waveform.SelectionChanged += (_, _) => ShowWaveform();
                    ShowWaveform();
                    NanoSourceProfile? ReadProfile()
                    {
                        bool cw = waveform.SelectedIndex == 1;
                        var value = new NanoSourceProfile(Read("extent-x"), Read("extent-y"), Read("extent-z"),
                            Read("amplitude"), cw ? Read("cw-end") : null, cw ? Read("cw-ramp") : 0)
                        {
                            VacuumMode = eigenmode.IsChecked == true,
                            Current = waveform.SelectedIndex == 2 ?
                                NanoSceneFile.ReadParameters<NanoCurrentSamples>(current.Editor.Text) : null,
                            Beam = beam.Enabled.IsChecked == true ?
                                NanoSceneFile.ReadParameters<NanoGaussianBeam>(beam.Editor.Text) : null,
                            Amplitudes = amplitudes.Enabled.IsChecked == true ?
                                NanoSceneFile.ReadParameters<NanoSourceArray>(amplitudes.Editor.Text) : null
                        };
                        return value == new NanoSourceProfile() ? null : value;
                    }
                    _readInspector = () =>
                    {
                        var items = sources.ToArray();
                        items[selected] = new(new((NanoFieldComponent)axis.SelectedIndex,
                            Read("dipole-x"), Read("dipole-y"), Read("dipole-z")), ReadProfile(),
                            Read("wavelength"), waveform.SelectedIndex == 0 ? Read("pulse-width") : source.GaussianWidthFs);
                        return m.WithSources(items);
                    };
                    help = "尺寸全为零时使用点源。沿一个、两个或三个方向设置尺寸可生成线源、面源或体源。";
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
                    Section("六面边界");
                    var walls = finite.Boundaries ?? new NanoFiniteBoundaries();
                    var selections = new[] { walls.XLow, walls.XHigh, walls.YLow, walls.YHigh, walls.ZLow, walls.ZHigh };
                    var faces = new ComboBox[6];
                    for (int i = 0; i < faces.Length; i++)
                    {
                        var boundary = selections[i];
                        faces[i] = new ComboBox
                        {
                            Name = "nano-wall-" + i, ItemsSource = new[] { "PML","PEC",Text("周期 (k=0)") },
                            SelectedIndex = (int)boundary, Padding = new Thickness(6,1)
                        };
                        Field(new[] { "X−","X+","Y−","Y+","Z−","Z+" }[i],faces[i]);
                    }
                    NanoFiniteBoundaries? ReadWalls()
                    {
                        NanoWall Pick(int i) => (NanoWall)faces[i].SelectedIndex;
                        var selected = new NanoFiniteBoundaries(Pick(0),Pick(1),Pick(2),Pick(3),Pick(4),Pick(5));
                        return selected == new NanoFiniteBoundaries() ? null : selected;
                    }
                    var options = m.Pml ?? new NanoPmlOptions(16 * m.MeshStep);
                    Box("pml-thickness", "PML 厚度", options.ThicknessNm);
                    Box("pml-reflection", "渐近反射系数", options.AsymptoticReflection, false);
                    Box("pml-stretch", "平均拉伸", options.MeanStretch, false);
                    _readInspector = () => m with
                    {
                        Finite = finite with
                        {
                            SizeXNm = Read("size-x"), SizeYNm = Read("size-y"), SizeZNm = Read("size-z"),
                            IncludeSubstrate = substrate.IsChecked == true, Boundaries = ReadWalls()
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
                        try { estimate.Text = FiniteSummary(NanoFiniteSolver.Plan(_readInspector()), finite.SolveCw != null); }
                        catch (InvalidDataException e) { estimate.Text = FiniteError(e.Message); }
                    }
                    foreach (var edit in _fields.Values) edit.TextChanged += (_, _) => PreviewDomain();
                    substrate.IsCheckedChanged += (_, _) => PreviewDomain();
                    foreach (var face in faces) face.SelectionChanged += (_, _) => PreviewDomain();
                    PreviewDomain();
                    help = "六面可设吸收层或理想电导体，周期边界须成对选择。各面均预留相同宽度的边缘区域。";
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
                    var monitors = m.Monitors.ToArray();
                    int active = _monitorIndex = Math.Clamp(_monitorIndex, 0, Math.Max(0, monitors.Length - 1));
                    if (monitors.Length > 0)
                        Entries(false, monitors.Select((f, i) => $"{i+1} · {f.Component} · {f.WavelengthNm:G6} nm").ToArray(), active);
                    var enabled = new CheckBox
                    {
                        Name = "nano-record-field", Content = Text("记录电磁场"),
                        IsChecked = m.FieldMonitor != null, IsEnabled = m.Finite == null && monitors.Length <= 1, Margin = PropertyMargin
                    };
                    target.Children.Add(enabled);
                    double initialNm = m.Precision?.FirstNm ?? m.BlochBand?.FirstNm ??
                        Math.Round(Math.Clamp(m.Wavelength, NanoSpectrumSolver.FirstNm, NanoSpectrumSolver.LastNm));
                    var setup = monitors.ElementAtOrDefault(active) ?? new NanoFieldMonitor(NanoFieldPlane.XZ, 0, NanoFieldComponent.Ex, initialNm);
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
                    var plane = SelectField("plane", "截面", ["XZ", "YZ", "XY", Text("斜截面")], (int)setup.Plane);
                    Box("field-offset", "截面位置", setup.OffsetNm);
                    var cut = setup.Section ?? new NanoSection(0, 0, 60, 80, 30, 0);
                    Box("cut-x", "中心 X", cut.XNm);
                    Box("cut-y", "中心 Y", cut.YNm);
                    Box("cut-width", "U 宽度", cut.WidthNm);
                    Box("cut-height", "V 高度", cut.HeightNm);
                    Box("cut-tilt", "法线倾角", cut.TiltDegrees, true, "°");
                    Box("cut-azimuth", "方位角", cut.AzimuthDegrees, true, "°");
                    var cutRows = _propertyRows.TakeLast(6).ToArray();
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
                    var harmonic = new CheckBox { Name = "nano-harminv", Content = Text("共振频率与 Q 值"),
                        Margin = PropertyMargin, IsChecked = position.Resonance != null };
                    target.Children.Add(harmonic);
                    var band = position.Resonance ?? new NanoResonanceBand(0, 450, 750);
                    Box("res-start", "分析起点", band.FromFs, true, "fs");
                    Box("res-min", "最短波长", band.MinNm);
                    Box("res-max", "最长波长", band.MaxNm);
                    var resonanceRows = _propertyRows.TakeLast(3).ToArray();
                    void EnableFields()
                    {
                        bool on = enabled.IsChecked == true;
                        plane.IsEnabled = component.IsEnabled = polarization.IsEnabled = on;
                        _fields["field-offset"].IsEnabled = _fields["field-wavelength"].IsEnabled = on;
                        probe.IsEnabled = on;
                        foreach (var row in cutRows) row.IsVisible = on && plane.SelectedIndex == (int)NanoFieldPlane.Oblique;
                        foreach (var row in pointRows) row.IsVisible = on && probe.IsChecked == true;
                        harmonic.IsVisible = on && probe.IsChecked == true;
                        foreach (var row in resonanceRows) row.IsVisible = harmonic.IsVisible && harmonic.IsChecked == true;
                    }
                    plane.SelectionChanged += (_, _) => EnableFields();
                    enabled.IsCheckedChanged += (_, _) => EnableFields();
                    probe.IsCheckedChanged += (_, _) => EnableFields();
                    harmonic.IsCheckedChanged += (_, _) => EnableFields();
                    EnableFields();
                    Func<NanoRadiationMonitor?>? readRadiation = null;
                    if (m.Finite is { } volume)
                    {
                        Section("近远场与光学力");
                        var enable = new CheckBox { Name = "nano-radiation", Content = Text("记录积分面"),
                            Margin = PropertyMargin, IsChecked = volume.Radiation != null };
                        target.Children.Add(enable);
                        var input = volume.Radiation ?? new NanoRadiationMonitor(NanoFieldPlane.XY, 0, 0,
                            m.MeshStep * 1.25, m.MeshStep * 3, m.MeshStep * 3, setup.WavelengthNm, 0, 0, 1000, false);
                        var orientation = SelectField("integration", "积分面", ["XZ", "YZ", "XY"], (int)input.Plane);
                        Box("surface-x", "中心 X", input.X);
                        Box("surface-y", "中心 Y", input.Y);
                        Box("surface-z", "中心 Z", input.Z);
                        Box("surface-width", "U 宽度", input.Width);
                        Box("surface-height", "V 高度", input.Height);
                        Box("surface-lambda", "波长", input.Wavelength);
                        Box("far-x", "远场 X", input.TargetX);
                        Box("far-y", "远场 Y", input.TargetY);
                        Box("far-z", "远场 Z", input.TargetZ);
                        var ldos = new CheckBox { Name = "nano-ldos", Content = Text("局域光学态密度 LDOS"),
                            Margin = PropertyMargin, IsChecked = input.Ldos };
                        target.Children.Add(ldos);
                        var decompose = new CheckBox { Name = "nano-decompose", Content = Text("真空零级模式分解"),
                            Margin = PropertyMargin, IsChecked = input.Decompose };
                        target.Children.Add(decompose);
                        var centered = new CheckBox { Name = "nano-centered-flux", Content = Text("通量取样于网格中心"),
                            Margin = PropertyMargin, IsChecked = input.CenteredFlux };
                        target.Children.Add(centered);
                        var rows = _propertyRows.TakeLast(10).ToArray();
                        var energy = Parameters("energy","能量积分体",input.EnergyVolume,
                            new NanoEnergyVolume(default,new(80,80,80)));
                        void EnableSurface()
                        {
                            foreach (var row in rows) row.IsVisible = enable.IsChecked == true;
                            ldos.IsVisible = enable.IsChecked == true;
                            decompose.IsVisible = enable.IsChecked == true;
                            centered.IsVisible = enable.IsChecked == true;
                            energy.Enabled.IsVisible = enable.IsChecked == true;
                            energy.Editor.IsVisible = energy.Enabled.IsVisible && energy.Enabled.IsChecked == true;
                        }
                        enable.IsCheckedChanged += (_, _) => EnableSurface();
                        EnableSurface();
                        readRadiation = () => enable.IsChecked != true ? null : new((NanoFieldPlane)orientation.SelectedIndex,
                            Read("surface-x"), Read("surface-y"), Read("surface-z"), Read("surface-width"),
                            Read("surface-height"), Read("surface-lambda"), Read("far-x"), Read("far-y"), Read("far-z"),
                            ldos.IsChecked == true)
                        {
                            Decompose = decompose.IsChecked == true, CenteredFlux = centered.IsChecked == true,
                            EnergyVolume = energy.Enabled.IsChecked == true ?
                                NanoSceneFile.ReadParameters<NanoEnergyVolume>(energy.Editor.Text) : null
                        };
                    }
                    help = "XZ、YZ、XY 的截面位置分别是 Y、X、Z。斜截面输入中心 Z，法线从 +Z 向 +X 倾斜，再绕 Z 轴旋转。";
                    _readInspector = () =>
                    {
                        if (enabled.IsChecked != true) return m.WithMonitors([]);
                        var items = monitors.Length == 0 ? new[] { setup } : monitors.ToArray();
                        items[active] = new((NanoFieldPlane)plane.SelectedIndex, Read("field-offset"),
                            (NanoFieldComponent)component.SelectedIndex, Read("field-wavelength"), polarization.SelectedIndex == 1)
                        {
                            Section = plane.SelectedIndex == (int)NanoFieldPlane.Oblique
                                ? new(Read("cut-x"), Read("cut-y"), Read("cut-width"), Read("cut-height"),
                                    Read("cut-tilt"), Read("cut-azimuth")) : null,
                            Probe = probe.IsChecked == true
                                ? new(Read("probe-x"), Read("probe-y"), Read("probe-z"), Read("probe-window"))
                                {
                                    Resonance = harmonic.IsChecked == true
                                        ? new(Read("res-start"), Read("res-min"), Read("res-max")) : null
                                } : null
                        };
                        var updated = m.WithMonitors(items);
                        return readRadiation == null ? updated : updated with
                        { Finite = updated.Finite! with { Radiation = readRadiation() } };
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
                        IsChecked = m.Finite?.VerifyMesh == true || m.CheckMesh || m.Precision != null,
                        IsEnabled = m.Precision == null
                    };
                    ToolTip.SetTip(subpixel, Text("按网格内材料占比计算色散响应。关闭后使用原始点采样。"));
                    ToolTip.SetTip(checkMesh, Text("运行两次 FDTD，逐偏振比较透射和反射功率，允许差值为 1 个百分点。"));
                    target.Children.Add(subpixel);
                    target.Children.Add(checkMesh);
                    if (m.Finite != null)
                    {
                        autoMesh.IsVisible = false;
                        ToolTip.SetTip(subpixel, Text("仅平均瞬时介电常数。色散极点仍在交错网格点取样。"));
                        ToolTip.SetTip(checkMesh, Text("间距减半并比较同一截面的复场，允许相对差为 1%。"));
                        help = "有限器件使用各向等距网格，基底和阵列按实际尺寸采样。";
                    }
                    var step = _fields["step"];
                    var preview = Label("");
                    Func<NanoContinuousWave?>? readCw = null;
                    if (m.Finite is { } cwDomain)
                    {
                        Box("threads", "计算线程数", cwDomain.Threads ?? 1, false);
                        var steady = new CheckBox { Name = "nano-cw", Content = Text("连续波稳态求解"),
                            Margin = PropertyMargin, IsChecked = cwDomain.SolveCw != null };
                        target.Children.Add(steady);
                        var cw = cwDomain.SolveCw ?? new NanoContinuousWave(2.25);
                        Box("cw-epsilon", "实体 εᵣ", cw.Permittivity, false);
                        ToolTip.SetTip(_fields["cw-epsilon"], Text("全部实体相对介电常数"));
                        Box("cw-tolerance", "相对残差上限", cw.Tolerance, false);
                        Box("cw-max", "迭代上限", cw.MaximumIterations, false);
                        Box("cw-l", "L", cw.L, false);
                        ToolTip.SetTip(_fields["cw-l"], "BiCGSTAB(L)");
                        var cwRows = _propertyRows.TakeLast(4).ToArray();
                        var eigen = new CheckBox { Name = "nano-eigen", Content = Text("求本征频率"),
                            Margin = PropertyMargin, IsChecked = cw.EigenSearch != null };
                        target.Children.Add(eigen);
                        var search = cw.EigenSearch ?? new NanoEigenSearch();
                        Box("eigen-tol", "本征频率相对容差", search.Tolerance, false);
                        Box("eigen-max", "本征迭代上限", search.MaximumSteps, false);
                        var eigenRows = _propertyRows.TakeLast(2).ToArray();
                        void ShowCw()
                        {
                            eigen.IsVisible = steady.IsChecked == true;
                            foreach (var row in cwRows) row.IsVisible = eigen.IsVisible;
                            foreach (var row in eigenRows) row.IsVisible = eigen.IsVisible && eigen.IsChecked == true;
                        }
                        int Parameter(string key)
                        {
                            double value = Read(key);
                            if (value != Math.Truncate(value) || value < 1 || value > int.MaxValue)
                                throw new InvalidDataException("请检查连续波介电常数、相对残差、迭代上限和 L。");
                            return (int)value;
                        }
                        readCw = () => steady.IsChecked != true ? null : new(Read("cw-epsilon"),
                            Read("cw-tolerance"), Parameter("cw-max"), Parameter("cw-l"))
                        {
                            EigenSearch = eigen.IsChecked == true ? new(Read("eigen-tol"), Parameter("eigen-max")) : null
                        };
                        eigen.IsCheckedChanged += (_, _) => { ShowCw(); UpdatePreview(); };
                        steady.IsCheckedChanged += (_, _) => { ShowCw(); UpdatePreview(); };
                        foreach (string key in new[] { "cw-epsilon", "cw-tolerance", "cw-max", "cw-l", "eigen-tol", "eigen-max" })
                            _fields[key].TextChanged += (_, _) => UpdatePreview();
                        ShowCw();
                    }
                    preview.Name = "nano-mesh-preview";
                    preview.Margin = new(15, 5);
                    target.Children.Add(preview);
                    int? ReadThreads()
                    {
                        double value = Read("threads");
                        if (value != Math.Truncate(value) || value < 1 || value > 256)
                            throw new InvalidDataException("计算线程数须为 1 到 256。");
                        return value == 1 ? null : (int)value;
                    }
                    NanoScene ReadMesh() => m with
                    {
                        MeshStep = Read("step"),
                        AutoMesh = autoMesh.IsChecked == true,
                        SubpixelInterfaces = subpixel.IsChecked == true,
                        Finite = m.Finite == null ? null : m.Finite with
                        {
                            VerifyMesh = checkMesh.IsChecked == true, SolveCw = readCw?.Invoke(), Threads = ReadThreads()
                        },
                        CheckMesh = m.Finite == null && (m.Precision != null ? m.CheckMesh : checkMesh.IsChecked == true)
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
                            if (m.Finite != null)
                            {
                                if (m.Finite.Source?.EndFs is double end)
                                    preview.Text = string.Join(Environment.NewLine, Text("实际间距") + " (nm)", spacing,
                                        $"{Text("PML 厚度")} {mesh.PmlThicknessNm:G5} nm",
                                        $"{Text("连续波")} · {Text("结束时间")} {end:G6} fs");
                                var candidate = ReadMesh();
                                if (candidate.Finite!.SolveCw is { } solve)
                                    preview.Text = string.Join(Environment.NewLine, Text("实际间距") + " (nm)", spacing,
                                        $"{Text("PML 厚度")} {mesh.PmlThicknessNm:G5} nm",
                                        $"CW · BiCGSTAB({solve.L}) · εᵣ {solve.Permittivity:G6}");
                                preview.Text += Environment.NewLine + FiniteSummary(NanoFiniteSolver.Plan(candidate), candidate.Finite.SolveCw != null);
                            }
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
                    if (m.Finite == null)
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

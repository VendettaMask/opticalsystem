using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using TransformCommand = OpticalSystemDesign.Core.NonSequential.NonSequentialTransform;
using Vector3D = OpticalSystemDesign.Core.Backend.Vector3D;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class NonSequentialObjectEditorPanel
{
    private Window? _transformWindow;

    private void AddTransformCommands(ContextMenu menu, Func<Guid[]> targets, Guid anchor)
    {
        void Command(string name, string title, string icon, Action<Guid[]> execute)
        {
            var item = new MenuItem { Name = "nsc-" + name, Icon = Glyph(icon) };
            UiLocalization.BindMenuItem(item, title);
            item.Click += (_, _) =>
            {
                if (_disposed || _document is null) return;
                var ids = targets().Prepend(anchor).Distinct().ToArray();
                if (!_selectedIds.SetEquals(ids)) SelectObjects(ids);
                if (!_selectedIds.SetEquals(ids)) return;
                execute(ids);
            };
            menu.Items.Add(item);
        }
        Command("edit-placement", "编辑位置与倾角", "table", ids =>
        {
            SelectObjects([ids[0]]);
            ShowObjectTable(true);
            Dispatcher.UIThread.Post(() =>
            {
                if (_disposed || !_grid.IsVisible || CurrentSelectionRow() is not { } row || row.Id != ids[0]) return;
                var x = _grid.Columns.OfType<MeasurementTextColumn>().First();
                _grid.ScrollIntoView(row, x);
                _grid.CurrentColumn = x;
                _grid.Focus();
            }, DispatcherPriority.Loaded);
        });
        menu.Items.Add(new Separator());
        Command("move", "移动…", "move", ids => OpenTransform("move", ids));
        Command("rotate", "旋转…", "action-reset-view", ids => OpenTransform("rotate", ids));
        Command("align", "对齐…", "target", ids => OpenTransform("align", ids));
    }

    internal void OpenTransform(string mode, Guid[] ids)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner || _document is null || _transformWindow is not null) return;
        var revision = _events.Revision;
        var rows = _document.Objects.ToDictionary(r => r.Id);
        var anchor = rows[ids[0]];
        var selected = ids.ToHashSet();
        bool FollowsSelection(Guid id)
        {
            while (rows[id].ReferenceObjectId is Guid parent)
            {
                if (selected.Contains(parent)) return true;
                id = parent;
            }
            return false;
        }
        var candidates = rows.Values.Where(r => !selected.Contains(r.Id) && !FollowsSelection(r.Id))
            .Select(r => new ObjectChoice(r.Id, $"{r.ObjectNumber} · {r.Name}")).ToArray();
        var window = new Window
        {
            Name = "nsc-transform",
            Width = 472,
            Height = Math.Clamp(owner.ClientSize.Height - 40, 360, mode == "move" ? 446 : 402),
            MinWidth = 300,
            MinHeight = 300,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        ThemeChrome.ApplyDialogDecoration(window);
        window.BindThemeResource(BackgroundProperty, ThemeResourceBindings.Surface);
        var title = mode switch { "move" => "移动对象", "rotate" => "旋转对象", _ => "对齐对象" };
        var heading = new TextBlock { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        var name = UiLocalization.Preserve(new TextBlock { Text = anchor.Name, TextTrimming = TextTrimming.CharacterEllipsis });
        ToolTip.SetTip(name, anchor.Name);
        name.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        UiLocalization.BindLanguage(window, () =>
        {
            window.Title = UiLocalization.Text(title);
            heading.Text = ids.Length == 1 ? UiLocalization.Format("对象 {0}", anchor.ObjectNumber)
                : UiLocalization.Format("已选 {0} 个对象 · 基准对象 {1}", ids.Length, anchor.ObjectNumber);
        });
        var body = new StackPanel { Spacing = 10, Margin = new Thickness(16, 12) };
        var error = new TextBlock { Name = "nsc-transform-error", TextWrapping = TextWrapping.Wrap, IsVisible = false };
        error.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextAccent);
        var apply = new Button { Name = "nsc-transform-apply", Content = new LocalIconLabel("action-accept", "应用"), Classes = { "accent" }, MinWidth = 88, IsDefault = true };
        var cancel = InspectorButton("取消");
        cancel.MinWidth = 72;
        cancel.Click += (_, _) => window.Close();
        window.KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; window.Close(); } };

        ComboBox Choice(string key, string label, params string[] labels)
        {
            var combo = new ComboBox { Name = "nsc-transform-" + key, ItemsSource = labels, SelectedIndex = 0 };
            InspectorChoices(combo, item => (string)item);
            body.Children.Add(InspectorLine(label, combo));
            return combo;
        }
        ComboBox Objects(string label)
        {
            var combo = new ComboBox
            {
                Name = "nsc-transform-target",
                ItemsSource = candidates,
                SelectedIndex = candidates.Length > 0 ? 0 : -1,
                ItemTemplate = new FuncDataTemplate<ObjectChoice>((obj, _) =>
                    UiLocalization.Preserve(new TextBlock { Text = obj?.Label, TextWrapping = TextWrapping.Wrap }))
            };
            body.Children.Add(InspectorLine(label, combo));
            return combo;
        }
        static Guid Target(ComboBox combo) => (combo.SelectedItem as ObjectChoice)?.Id ??
            throw new InvalidOperationException(UiLocalization.Text("没有可选的目标对象。"));
        static TextBox Number(string key, double value = 0) => new()
        {
            Name = "nsc-transform-" + key,
            Text = value.ToString("R", CultureInfo.InvariantCulture),
            Classes = { ProductFonts.NumericClass },
            MinWidth = 0
        };
        static double Read(TextBox box)
        {
            if (double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value)) return value;
            box.Focus(); box.SelectAll();
            throw new FormatException(UiLocalization.Text("请输入有效数值。"));
        }
        (StackPanel Panel, Func<Vector3D> Read) VectorInputs(string key, string label, Vector3D initial)
        {
            var group = new StackPanel { Spacing = 8 };
            var caption = new TextBlock { FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
            UiLocalization.BindLanguage(caption, () => caption.Text = UiLocalization.Text(label));
            group.Children.Add(caption);
            var x = Number(key + "-x", initial.X);
            var y = Number(key + "-y", initial.Y);
            var z = Number(key + "-z", initial.Z);
            group.Children.Add(InspectorLine("X", x));
            group.Children.Add(InspectorLine("Y", y));
            group.Children.Add(InspectorLine("Z", z));
            body.Children.Add(group);
            return (group, () => new(Read(x), Read(y), Read(z)));
        }
        static CheckBox Flag(string label, bool value = true)
        {
            var check = new CheckBox { IsChecked = value };
            UiLocalization.BindLanguage(check, () => check.Content = UiLocalization.Text(label));
            return check;
        }
        static void ShowLine(Control control, bool visible) => ((Grid)control.Parent!).IsVisible = visible;
        Func<TransformCommand> command;
        var origin = _service.GetWorldOrigin(anchor.Id);
        if (mode == "move")
        {
            var method = Choice("method", "移动方式", "相对平移", "绝对定位", "沿向量移动");
            var frame = Choice("frame", "坐标系", "全局坐标系", "对象局部坐标系");
            var offset = VectorInputs("delta", "位移量 (mm)", default);
            var destination = VectorInputs("position", "目标位置 (mm)", origin);
            var direction = VectorInputs("direction", "方向向量", new(0, 0, 1));
            var distance = Number("distance");
            body.Children.Add(InspectorLine("距离 (mm)", distance));
            var sheets = Flag("同步平移重合球面", false);
            if (ids.Length == 1 && anchor.Parameters is Application.Contracts.SphereParameters &&
                _service.CoincidentSphericalSheets(anchor.Id) is { Count: > 0 } numbers)
            {
                sheets.Name = "nsc-field-moveCoincidentSheets";
                UiLocalization.BindLanguage(sheets, () => ToolTip.SetTip(sheets,
                    UiLocalization.Format("随球体平移的对象编号为 {0}", string.Join(", ", numbers))));
                body.Children.Add(sheets);
            }
            void Update()
            {
                offset.Panel.IsVisible = method.SelectedIndex == 0;
                destination.Panel.IsVisible = method.SelectedIndex == 1;
                direction.Panel.IsVisible = method.SelectedIndex == 2;
                ShowLine(frame, method.SelectedIndex != 1);
                ShowLine(distance, method.SelectedIndex == 2);
            }
            method.SelectionChanged += (_, _) => Update();
            Update();
            command = () =>
            {
                var value = method.SelectedIndex switch { 1 => destination.Read(), 2 => direction.Read(), _ => offset.Read() };
                if (method.SelectedIndex == 2)
                {
                    if (!(value.Length > 0) || !double.IsFinite(value.Length)) throw new FormatException(UiLocalization.Text("方向向量不能为零。"));
                    value = value / value.Length * Read(distance);
                }
                return new TransformCommand.Move(value, method.SelectedIndex != 1 && frame.SelectedIndex == 1,
                    method.SelectedIndex == 1, sheets.IsChecked == true);
            };
        }
        else if (mode == "rotate")
        {
            var frame = Choice("frame", "坐标系", "全局坐标系", "对象局部坐标系");
            var axes = new WrapPanel { ItemSpacing = 12 };
            var buttons = new[] { "X", "Y", "Z", "自定义" }.Select(label =>
            {
                var radio = new RadioButton { GroupName = "axis", Name = "nsc-axis-" + axes.Children.Count };
                UiLocalization.BindLanguage(radio, () => radio.Content = UiLocalization.Text(label));
                axes.Children.Add(radio);
                return radio;
            }).ToArray();
            buttons[0].IsChecked = true;
            body.Children.Add(InspectorLine("旋转轴", axes));
            var custom = VectorInputs("axis", "方向向量", new(0, 0, 1));
            custom.Panel.IsVisible = false;
            buttons[3].IsCheckedChanged += (_, _) => custom.Panel.IsVisible = buttons[3].IsChecked == true;
            var angle = Number("angle");
            body.Children.Add(InspectorLine("旋转角度 (°)", angle));
            var pivot = Choice("center", "旋转中心", "所选对象原点", "全局原点", "其他对象原点", "自定义坐标");
            var target = Objects("基准对象");
            var coordinates = VectorInputs("pivot", "全局坐标 (mm)", origin);
            var readout = new TextBlock { Classes = { ProductFonts.NumericClass }, TextWrapping = TextWrapping.Wrap };
            body.Children.Add(InspectorLine("中心 (mm)", readout));
            Vector3D Center() => pivot.SelectedIndex switch
            {
                1 => default,
                2 => _service.GetWorldOrigin(Target(target)),
                3 => coordinates.Read(),
                _ => origin
            };
            void Update()
            {
                ShowLine(target, pivot.SelectedIndex == 2);
                coordinates.Panel.IsVisible = pivot.SelectedIndex == 3;
                ShowLine(readout, !coordinates.Panel.IsVisible);
                if (coordinates.Panel.IsVisible) return;
                if (pivot.SelectedIndex == 2 && target.SelectedItem is null) { readout.Text = UiLocalization.Text("没有可选的目标对象。"); return; }
                var c = Center();
                readout.Text = FormattableString.Invariant($"X {c.X:G8}   Y {c.Y:G8}   Z {c.Z:G8}");
            }
            pivot.SelectionChanged += (_, _) => Update();
            target.SelectionChanged += (_, _) => Update();
            Update();
            command = () => new TransformCommand.Rotate(buttons[0].IsChecked == true ? new(1, 0, 0)
                : buttons[1].IsChecked == true ? new(0, 1, 0) : buttons[2].IsChecked == true ? new(0, 0, 1) : custom.Read(),
                Read(angle), Center(), frame.SelectedIndex == 1);
        }
        else
        {
            var target = Objects("目标对象");
            var method = Choice("method", "对齐方式", "原点对齐", "方向对齐", "原点与方向对齐");
            var frame = Choice("frame", "坐标系", "全局坐标系", "目标对象坐标系");
            var axes = new WrapPanel { ItemSpacing = 16 };
            var flags = new[] { Flag("X"), Flag("Y"), Flag("Z") };
            foreach (var flag in flags) axes.Children.Add(flag);
            body.Children.Add(InspectorLine("选择对齐轴", axes));
            var note = new TextBlock { TextWrapping = TextWrapping.Wrap };
            UiLocalization.BindLanguage(note, () => note.Text = UiLocalization.Text("仅沿勾选轴移动，目标对象保持不动。"));
            body.Children.Add(note);
            method.SelectionChanged += (_, _) =>
            {
                note.IsVisible = method.SelectedIndex != 1;
                ShowLine(axes, note.IsVisible);
                ShowLine(frame, note.IsVisible);
            };
            if (candidates.Length == 0)
            {
                apply.IsEnabled = false;
                error.IsVisible = true;
                error.Text = UiLocalization.Text("没有可选的目标对象。");
            }
            command = () =>
            {
                bool Axis(int i) => method.SelectedIndex != 1 && flags[i].IsChecked == true;
                if (!Axis(0) && !Axis(1) && !Axis(2) && method.SelectedIndex != 1)
                    throw new FormatException(UiLocalization.Text("请至少选择一个对齐轴。"));
                return new TransformCommand.Align(Target(target), Axis(0), Axis(1), Axis(2), method.SelectedIndex != 0, frame.SelectedIndex == 1);
            };
        }
        apply.Click += (_, _) =>
        {
            try
            {
                if (_disposed || _events.Revision != revision) throw new InvalidOperationException(UiLocalization.Text("场景已更改，请重新打开操作窗口。"));
                _service.TransformObjects(ids, command());
                _poseEditRevision = _events.Revision;
                window.Close();
            }
            catch (Exception ex) { error.Text = UiLocalization.Text(ex.Message); error.IsVisible = true; }
        };
        var style = ObjectStyle(anchor.Kind, anchor.Parameters);
        var labels = new StackPanel { Children = { heading, name } };
        Grid.SetColumn(labels, 1);
        var header = PaneHeader("nsc-transform-header", new Grid
        {
            ColumnDefinitions = new("Auto,*"),
            ColumnSpacing = 10,
            Margin = new Thickness(16, 10),
            Children = { CategoryIcon(style.Icon, style.ColorKey), labels }
        });
        var scroll = new ScrollViewer { Content = body, AllowAutoHide = false, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        var actions = new StackPanel
        {
            Margin = new Thickness(16, 8),
            Spacing = 8,
            Children =
        {
            error, new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, ItemSpacing = 8, Children = { cancel, apply } }
        }
        };
        var footer = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = actions };
        footer.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        footer.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Workspace);
        Grid.SetRow(scroll, 1); Grid.SetRow(footer, 2);
        window.Content = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Children = { header, scroll, footer } };
        PositionBesideSelection(owner, window);
        _transformWindow = window;
        window.Closed += (_, _) => _transformWindow = null;
        _ = window.ShowDialog(owner);
    }
}

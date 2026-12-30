using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class MultiConfigurationPanel
{
    private sealed record ParameterChoice(MultiConfigurationParameterKind Kind, string Label, bool Global = false)
    {
        public bool IsDrawing => Kind is MultiConfigurationParameterKind.HideSurface or MultiConfigurationParameterKind.SkipRayDrawing;
        public override string ToString() => UiLocalization.Text(Label);
    }
    private sealed record OperandDisplay(MultiConfigurationOperandRowDto? Row, string Code, string[] Values, IReadOnlyList<double> NumericValues, int? ThicknessSurface = null)
    {
        public int ColorIndex => OperandRowColors.Category(Binding?.Kind);
        public string Number => Row?.Number.ToString(CultureInfo.InvariantCulture) ?? "—";
        public string Surface => Row?.Kind is MultiConfigurationParameterKind.Temperature or MultiConfigurationParameterKind.Pressure or MultiConfigurationParameterKind.PrimaryWavelength or MultiConfigurationParameterKind.StopSurface or MultiConfigurationParameterKind.FieldDefinition or MultiConfigurationParameterKind.AfocalImageSpace or MultiConfigurationParameterKind.ObjectSpaceTelecentric or MultiConfigurationParameterKind.ApodizationType or MultiConfigurationParameterKind.ApodizationFactor or MultiConfigurationParameterKind.ApertureType
            ? "—" : Row?.Kind is MultiConfigurationParameterKind.FieldX or MultiConfigurationParameterKind.FieldY or MultiConfigurationParameterKind.FieldWeight
            or MultiConfigurationParameterKind.VignetteDecenterX or MultiConfigurationParameterKind.VignetteDecenterY or MultiConfigurationParameterKind.VignetteCompressionX or MultiConfigurationParameterKind.VignetteCompressionY
            ? $"F{Row.SurfaceNumber}" : Row?.Kind is MultiConfigurationParameterKind.Wavelength or MultiConfigurationParameterKind.WavelengthWeight
            ? $"λ{Row.SurfaceNumber}" : Row?.ParameterNumber is { } parameter ? $"{Row.SurfaceNumber}/{parameter}"
            : (Row?.SurfaceNumber ?? ThicknessSurface)?.ToString(CultureInfo.InvariantCulture) ?? "—";
        public MultiConfigurationOperandBindingDto? Binding => Row is not null ? new(Row.Kind, Row.SurfaceNumber, Row.Parameter)
            : ThicknessSurface.HasValue ? new(MultiConfigurationParameterKind.Thickness, ThicknessSurface.Value) : null;
    }
    private readonly DataGrid _operandGrid = new()
    {
        Name = "MultiConfigurationOperands",
        AutoGenerateColumns = false,
        IsReadOnly = true,
        HorizontalAlignment = HorizontalAlignment.Left,
        ClipToBounds = true,
        GridLinesVisibility = DataGridGridLinesVisibility.All,
        HeadersVisibility = DataGridHeadersVisibility.Column,
        CanUserResizeColumns = true,
        FrozenColumnCount = 3,
        RowHeight = UiDensity.CompactTableRowHeight,
        ColumnHeaderHeight = UiDensity.TableHeaderHeight
    };
    private readonly ComboBox _operandKind = new() { Name = "MultiConfigurationOperandKind", MinWidth = 150 };
    private readonly TextBox _operandSurface = new() { Name = "MultiConfigurationOperandTarget", Text = "1", Width = 64 };
    private readonly TextBox _operandConfiguration = new() { Name = "MultiConfigurationOperandConfiguration", Text = "1", Width = 64 };
    private readonly TextBox _operandValue = new() { Name = "MultiConfigurationOperandValue", Width = 130 };
    private readonly TextBlock _operandValueLabel = Label("值");
    private readonly TextBlock _operandMessage = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 6) };
    private long _operandRevision;
    private MultiConfigurationOperandBindingDto? _insertedBinding;
    private MultiConfigurationOperandRowDto[] _copiedOperands = [];
    private bool _operandDraft;
    private bool _loadingOperand;
    private MultiConfigurationOperandBindingDto? _editingBinding;
    private int _editingConfiguration;
    private readonly TextBlock _matrixPosition = new() { Name = "MultiConfigurationPosition", VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _operandPosition = new() { Name = "MultiConfigurationOperandPosition", VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _operandProperties = new() { Name = "MultiConfigurationOperandProperties", IsVisible = false };
    private readonly List<Control> _operandEditControls = new();
    private readonly List<Control> _operandBindingControls = new();
    private readonly List<Control> _operandNumericControls = new();
    private Button? _applyOperandValue;
    private readonly List<(Border Cell, OperandDisplay Row, int Configuration)> _matrixCells = new();
    private Button? _previousMatrixConfiguration;
    private Button? _nextMatrixConfiguration;
    private Button? _previousMatrixOperand;
    private Button? _nextMatrixOperand;
    private bool _refreshingOperandTable;

    private Control BuildOperandTable()
    {
        _operandKind.ItemsSource = new[]
        {
            new ParameterChoice(MultiConfigurationParameterKind.Thickness, "THIC · 厚度"),
            new ParameterChoice(MultiConfigurationParameterKind.Curvature, "CRVT · 曲率"),
            new ParameterChoice(MultiConfigurationParameterKind.Conic, "CONN · 圆锥系数"),
            new ParameterChoice(MultiConfigurationParameterKind.SemiDiameter, "SDIA · 半口径"),
            new ParameterChoice(MultiConfigurationParameterKind.Material, "GLSS · 材料"),
            new ParameterChoice(MultiConfigurationParameterKind.FieldX, "XFIE · 视场 X"),
            new ParameterChoice(MultiConfigurationParameterKind.FieldY, "YFIE · 视场 Y"),
            new ParameterChoice(MultiConfigurationParameterKind.FieldWeight, "FLWT · 视场权重"),
            new ParameterChoice(MultiConfigurationParameterKind.Wavelength, "WAVE · 波长（µm）"),
            new ParameterChoice(MultiConfigurationParameterKind.WavelengthWeight, "WLWT · 波长权重"),
            new ParameterChoice(MultiConfigurationParameterKind.VignetteDecenterX, "FVDX · 渐晕 X 偏心"),
            new ParameterChoice(MultiConfigurationParameterKind.VignetteDecenterY, "FVDY · 渐晕 Y 偏心"),
            new ParameterChoice(MultiConfigurationParameterKind.VignetteCompressionX, "FVCX · 渐晕 X 压缩"),
            new ParameterChoice(MultiConfigurationParameterKind.VignetteCompressionY, "FVCY · 渐晕 Y 压缩"),
            new ParameterChoice(MultiConfigurationParameterKind.PrimaryWavelength, "PRWV · 主波长号", Global: true),
            new ParameterChoice(MultiConfigurationParameterKind.StopSurface, "STPS · 光阑面号", Global: true),
            new ParameterChoice(MultiConfigurationParameterKind.FieldDefinition, "FLTP · 视场类型", Global: true),
            new ParameterChoice(MultiConfigurationParameterKind.AfocalImageSpace, "AFOC · 无焦像空间", Global: true),
            new ParameterChoice(MultiConfigurationParameterKind.ObjectSpaceTelecentric, "TELE · 物方远心", Global: true),
            new ParameterChoice(MultiConfigurationParameterKind.ApodizationType, "APDT · 变迹类型", Global: true),
            new ParameterChoice(MultiConfigurationParameterKind.ApodizationFactor, "APDF · 变迹因子", Global: true),
            new ParameterChoice(MultiConfigurationParameterKind.ApertureType, "SATP · 系统孔径类型", Global: true),
            new ParameterChoice(MultiConfigurationParameterKind.HideSurface, "SDRW · 隐藏表面"),
            new ParameterChoice(MultiConfigurationParameterKind.SkipRayDrawing, "SRTS · 跳过绘图节点"),
            new ParameterChoice(MultiConfigurationParameterKind.Temperature, "TEMP · 温度（°C）", Global: true),
            new ParameterChoice(MultiConfigurationParameterKind.Pressure, "PRES · 气压（atm）", Global: true),
            new ParameterChoice(MultiConfigurationParameterKind.ChipZone, "CHZN · 崩边余量"),
            new ParameterChoice(MultiConfigurationParameterKind.MechanicalSemiDiameter, "MCSD · 机械半口径")
        };
        _operandKind.SelectionChanged += (_, _) =>
        {
            var global = (_operandKind.SelectedItem as ParameterChoice)?.Global == true;
            _operandSurface.IsReadOnly = global;
            if (global) _operandSurface.Text = "—";
            else if (_operandSurface.Text == "—") _operandSurface.Text = "1";
        };
        _operandKind.SelectedIndex = 0;
        AutomationProperties.SetName(_operandKind, "多配置行类型");
        AutomationProperties.SetName(_operandSurface, "多配置行表面号");
        AutomationProperties.SetName(_operandConfiguration, "编辑配置号（从 1 开始）");
        AutomationProperties.SetName(_operandValue, "多配置单元格值");
        AutomationProperties.SetHelpText(_operandGrid, "Op# 是这里的行号；每个配置列显示该绑定参数的实际数值。");
        _operandGrid.BindThemeResource(DataGrid.RowBackgroundProperty, ThemeResourceBindings.Surface);
        _operandGrid.LayoutUpdated += OnOperandGridLayoutUpdated;
        _operandGrid.Styles.Add(new Style(s => s.OfType<DataGridColumnHeader>())
        {
            Setters = { new Setter(TemplatedControl.FontWeightProperty, FontWeight.Bold) }
        });
        _operandGrid.SelectionChanged += (_, _) => { if (!_refreshingOperandTable) { LoadOperandValue(); RefreshMatrixHeader(); } };
        _operandGrid.AddHandler(InputElement.PointerPressedEvent, OnMatrixPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        _operandGrid.CurrentCellChanged += (_, _) =>
        {
            if (!_refreshingOperandTable && !_operandDraft && !_pickupDraft && _operandGrid.CurrentColumn?.Tag is int index)
                _operandConfiguration.Text = (index + 1).ToString(CultureInfo.InvariantCulture);
        };
        _operandConfiguration.TextChanged += (_, _) => { if (!_refreshingOperandTable) { LoadOperandValue(); RefreshMatrixSelection(); } };
        _operandValue.PropertyChanged += (_, args) =>
        { if (args.Property == TextBox.TextProperty && !_loadingOperand) _operandDraft = true; };
        var toolbar = new WrapPanel { Orientation = Orientation.Horizontal };
        toolbar.Children.Add(Label("类型")); toolbar.Children.Add(_operandKind);
        toolbar.Children.Add(Label("表面/编号")); toolbar.Children.Add(_operandSurface);
        OperandRowContextMenu.Attach(_operandGrid, _events, item => (item as OperandDisplay)?.Row?.Number,
            insert: index => ExecuteOperandAction("InsertMultiConfigurationOperand", () => InsertOperand(index)),
            delete: indices => ExecuteOperandAction("RemoveMultiConfigurationOperand", () => RemoveOperands(indices)),
            copy: indices =>
            {
                var rows = DisplayedOperands();
                _copiedOperands = indices.Select(i => rows[i]).ToArray();
            },
            paste: indices => ExecuteOperandAction("PasteMultiConfigurationOperand",
                () => _configurations.PasteOperandValues(PasteTargets(indices), _operandRevision)),
            pasteCount: indices => PasteTargets(indices).Length, pasteValues: true);
        toolbar.Children.Add(ActionButton("新增行", "action-add", "AddMultiConfigurationOperand", () => InsertOperand(null)));
        toolbar.Children.Add(ActionButton("上移", "action-move-up", "MoveMultiConfigurationOperandUp", () => MoveOperand(-1)));
        toolbar.Children.Add(ActionButton("下移", "action-move-down", "MoveMultiConfigurationOperandDown", () => MoveOperand(1)));
        toolbar.Children.Add(ActionButton("删除行", "action-delete", "RemoveMultiConfigurationOperand", () => RemoveOperands(
            _operandGrid.SelectedItems.OfType<OperandDisplay>().Where(item => item.Row is not null)
                .Select(item => item.Row!.Number - 1).Order().ToArray())));
        _operandBindingControls.AddRange(toolbar.Children.OfType<Button>().Where(b => b.Name != "AddMultiConfigurationOperand"));
        var editor = new WrapPanel { Orientation = Orientation.Horizontal };
        editor.Children.Add(Label("配置号")); editor.Children.Add(_operandConfiguration);
        editor.Children.Add(_operandValueLabel); editor.Children.Add(_operandValue);
        var apply = ActionButton("应用数值", "action-accept", "ApplyMultiConfigurationValue", () =>
        {
            var selected = _operandGrid.SelectedItem as OperandDisplay ?? throw new InvalidOperationException("请先选择多配置操作数行。");
            var configuration = PositiveInteger(_operandConfiguration.Text, "配置号");
            if (_editingBinding is null || _editingBinding != selected.Binding
                || configuration != _editingConfiguration)
                throw new InvalidOperationException("输入仍属于之前选择的单元格；请先还原输入，再编辑当前单元格。");
            if (selected.Row?.Kind == MultiConfigurationParameterKind.Material)
            {
                _configurations.SetOperandTextValue(selected.Row.Number, configuration - 1, _operandValue.Text ?? string.Empty, _operandRevision);
                return;
            }
            if (!double.TryParse(_operandValue.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value))
                throw new ArgumentException("请输入有限数值；曲率单位为 mm⁻¹，厚度和半口径为 mm。");
            if (selected.Row is not null) _configurations.SetOperandValue(selected.Row.Number, configuration - 1, value, _operandRevision);
            else if (selected.ThicknessSurface.HasValue) _configurations.SetThickness(configuration - 1, selected.ThicknessSurface.Value, value, _operandRevision);
        });
        _applyOperandValue = apply;
        apply.Classes.Add("accent"); editor.Children.Add(apply);
        editor.Children.Add(ActionButton("还原输入", "action-undo", "ReloadMultiConfigurationValue", () => { _operandDraft = false; _pickupDraft = false; LoadOperandValue(); }));
        var variableBar = new WrapPanel { Orientation = Orientation.Horizontal };
        variableBar.Children.Add(ActionButton("设为变量", "optimization-adjust", "SetMultiConfigurationVariable", () => SetCellVariable(true)));
        variableBar.Children.Add(ActionButton("取消变量", "optimization-variables-clear", "ClearMultiConfigurationVariable", () => SetCellVariable(false)));
        variableBar.Children.Add(new TextBlock { Text = "V = 联合变量；P = 拾取；其他配置无需先激活", VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
        _operandEditControls.AddRange(new Control[] { _operandConfiguration, _operandValue, apply });
        _operandNumericControls.AddRange(variableBar.Children.OfType<Button>());
        var pickup = BuildPickupEditor();
        _operandNumericControls.AddRange(pickup.GetLogicalDescendants().OfType<Control>().Where(c => c is TextBox or Button));
        var hint = new TextBlock
        {
            Text = "Op# 为可编辑操作数行号。APER 为只读系统孔径，请在系统选项中修改；它不占用 Op#，不改变拾取或评价函数行引用。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, 4)
        };
        var differencesHint = new TextBlock
        {
            Text = "未登记的有限厚度差异也会显示为 THIC 行，可编辑厚度但不占用 Op#；设置变量或拾取前需新增对应操作数行。",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(4, 0, 4, 4)
        };
        _operandProperties.Child = new StackPanel { Children = { toolbar, editor, variableBar, pickup, hint, differencesHint } };
        _operandMessage.Bind(IsVisibleProperty, new Binding(nameof(TextBlock.Text))
        {
            Source = _operandMessage,
            Converter = StringConverters.IsNotNullOrEmpty
        });
        var header = new StackPanel { Children = { BuildMatrixHeader(), BuildThermalEditor(), _operandProperties } };
        var root = new DockPanel(); DockPanel.SetDock(header, Avalonia.Controls.Dock.Top); DockPanel.SetDock(_operandMessage, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(header); root.Children.Add(_operandMessage); root.Children.Add(_operandGrid);
        return root;
    }

    private Button ActionButton(string text, string? icon, string name, Action action)
    {
        var button = new Button { Content = text, Name = name, Margin = new Thickness(4, 2), MinWidth = 72 };
        if (icon is not null) button.ContentTemplate = LocalIconLabel.Template(icon);
        button.Click += (_, _) => ExecuteOperandAction(name, action);
        return button;
    }

    private void ExecuteOperandAction(string name, Action action)
    {
        if (_disposed) return;
        try
        {
            if (name is "ToggleMultiConfigurationProperties" or "ToggleThermalEditor") { action(); return; }
            if (_pickupDraft && name is not ("ApplyMultiConfigurationPickup" or "ApplyThermalPickup" or "ReloadMultiConfigurationValue"))
                throw new InvalidOperationException("请先应用拾取设置或还原输入。");
            if (_operandDraft && name is not ("ApplyMultiConfigurationValue" or "ReloadMultiConfigurationValue"))
                throw new InvalidOperationException("请先应用或还原当前单元格输入。");
            action(); _operandDraft = false; _pickupDraft = false; RefreshOperandTable();
            _operandMessage.Text = name == "ReloadMultiConfigurationValue" ? "已重新读取当前单元格。" : "多配置行表已更新。";
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or NotSupportedException)
        { _operandMessage.Text = exception.Message; }
    }

    private List<MultiConfigurationOperandBindingDto> Bindings() => _configurations.GetOperandRows()
        .Select(row => new MultiConfigurationOperandBindingDto(row.Kind, row.SurfaceNumber, row.Parameter)).ToList();
    private OperandDisplay SelectedOperand() => _operandGrid.SelectedItem is OperandDisplay { Row: not null } selected
        ? selected : throw new InvalidOperationException("请选择可编辑操作数；APER 请在系统选项中修改。");
    private static int PositiveInteger(string? text, string label) =>
        int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value > 0
            ? value : throw new ArgumentException($"{label}必须是从 1 开始的整数。");

    private void InsertOperand(int? index)
    {
        if (_operandKind.SelectedItem is not ParameterChoice choice) throw new InvalidOperationException("请选择行类型。");
        var target = choice.Global || choice.IsDrawing && _operandSurface.Text?.Trim() == "0"
            ? 0 : PositiveInteger(_operandSurface.Text, "表面号");
        var rows = Bindings();
        var binding = new MultiConfigurationOperandBindingDto(choice.Kind, target);
        rows.Insert(index ?? rows.Count, binding);
        _configurations.ReplaceOperandRows(rows, _operandRevision);
        _insertedBinding = binding;
    }

    private MultiConfigurationOperandRowDto[] DisplayedOperands() => _operandGrid.ItemsSource!.Cast<OperandDisplay>()
        .Select(item => item.Row).OfType<MultiConfigurationOperandRowDto>().ToArray();

    private (int Row, MultiConfigurationOperandRowDto Source)[] PasteTargets(int[] indices)
    {
        if (indices.Length == 0 || _copiedOperands.Length == 0 || _operandRevision != _events.Revision) return [];
        // A single target starts a contiguous block. An explicit selection may be non-contiguous.
        if (indices.Length == 1 && _copiedOperands.Length > 1)
            indices = Enumerable.Range(indices[0], _copiedOperands.Length).ToArray();
        if (_copiedOperands.Length != 1 && _copiedOperands.Length != indices.Length) return [];
        var rows = DisplayedOperands();
        var changes = new (int, MultiConfigurationOperandRowDto)[indices.Length];
        for (var i = 0; i < indices.Length; i++)
        {
            var source = _copiedOperands[_copiedOperands.Length == 1 ? 0 : i];
            var target = indices[i];
            if (target >= rows.Length || !rows[target].CanPasteValuesFrom(source)) return [];
            changes[i] = (target + 1, source);
        }
        return changes;
    }

    private void RemoveOperands(int[] indices)
    {
        if (indices.Length == 0) return;
        var rows = Bindings();
        for (var i = indices.Length - 1; i >= 0; i--) rows.RemoveAt(indices[i]);
        _configurations.ReplaceOperandRows(rows, _operandRevision);
    }

    private void MoveOperand(int delta)
    {
        var selected = SelectedOperand(); var rows = Bindings(); var index = selected.Row!.Number - 1; var next = index + delta;
        if (next < 0 || next >= rows.Count) throw new InvalidOperationException("该行已到达列表边界。");
        (rows[index], rows[next]) = (rows[next], rows[index]);
        _configurations.ReplaceOperandRows(rows, _operandRevision);
    }

    private void RefreshOperandTable()
    {
        if ((_operandDraft || _pickupDraft) && _operandRevision != _events.Revision)
        {
            _operandMessage.Text = "工程已变化；当前输入已保留，请还原输入后重新编辑。";
            return;
        }
        var selectedDisplay = _operandGrid.SelectedItem as OperandDisplay;
        var selectedBindings = _operandGrid.SelectedItems.OfType<OperandDisplay>()
            .Where(item => item.Row is not null).Select(item => item.Binding).ToHashSet();
        var rows = _configurations.GetOperandRows();
        var state = _configurations.GetNavigationState();
        _refreshingOperandTable = true;
        _matrixCells.Clear();
        _operandGrid.Columns.Clear();
        var thermalMatrix = rows.Any(row => row.Pickups.Any(p => p is { Thermal: true }));
        _operandGrid.Columns.Add(new DataGridTextColumn { Header = "Op#", Binding = new Binding(nameof(OperandDisplay.Number)), Width = new DataGridLength(52) });
        _operandGrid.Columns.Add(new DataGridTextColumn { Header = new TextBlock { Text = $"活动: {state.ActiveIndex + 1}/{state.Count}" }, Binding = new Binding(nameof(OperandDisplay.Code)), Width = new DataGridLength(thermalMatrix ? 100 : 110) });
        var hasSystemRows = rows.Any(row => row.Units is not null);
        _operandGrid.Columns.Add(new DataGridTextColumn { Header = hasSystemRows ? "表面/编号" : "表面", Binding = new Binding(nameof(OperandDisplay.Surface)), Width = new DataGridLength(74) });
        for (var i = 0; i < state.Count; i++) _operandGrid.Columns.Add(MatrixColumn(i, state.ActiveIndex, state.Count, thermalMatrix));
        var aperture = _configurations.GetApertureValues();
        var differences = _configurations.GetThicknessDifferences()
            .Where(row => !rows.Any(binding => binding.Kind == MultiConfigurationParameterKind.Thickness && binding.SurfaceNumber == row.SurfaceNumber))
            .Select(row => new OperandDisplay(null, "THIC", row.Values.Select(v => v.ToString("G12", CultureInfo.InvariantCulture)).ToArray(), row.Values, row.SurfaceNumber));
        string DisplayValue(double value, bool marked)
        {
            var text = value.ToString("G12", CultureInfo.InvariantCulture);
            if (!thermalMatrix) return text;
            // Leave room for the solve marker. The editor and tooltip keep full precision.
            int limit = state.Count <= 2 ? 17 : 13;
            if (marked) limit -= 2;
            for (int digits = 11; text.Length > limit && digits >= 4; digits--)
                text = value.ToString($"G{digits}", CultureInfo.InvariantCulture);
            return text;
        }
        var display = rows.Select(row => new OperandDisplay(row, OperandCode(row),
            row.Pickups.Select((pickup, index) => (row.TextValues?[index] ?? DisplayValue(row.Values[index], pickup is not null || row.Variables[index]))
                + (pickup is { Thermal: true } ? "  T" : pickup is not null ? "  P" : row.Variables[index] ? "  V" : string.Empty)).ToArray(), row.Values))
            .Concat(differences)
            .Prepend(new OperandDisplay(null, "APER", aperture.Select(v => v.ToString("G12", CultureInfo.InvariantCulture)).ToArray(), aperture)).ToArray();
        _operandRevision = _events.Revision;
        _operandGrid.ItemsSource = display;
        var selectedBinding = _insertedBinding ?? selectedDisplay?.Binding;
        _operandGrid.SelectedItem = (selectedDisplay is null && _insertedBinding is null ? null
            : display.FirstOrDefault(row => row.Binding == selectedBinding))
            ?? display.FirstOrDefault(row => row.Binding is not null) ?? display[0];
        if (_insertedBinding is null && selectedBindings.Count > 1)
        {
            var remaining = display.Where(item => item.Row is not null && selectedBindings.Contains(item.Binding)).ToArray();
            if (remaining.Length > 0) OperandRowContextMenu.SelectRows(_operandGrid, remaining);
        }
        if (_insertedBinding is not null)
        {
            _insertedBinding = null;
            _operandGrid.ScrollIntoView(_operandGrid.SelectedItem, null);
        }
        if (!int.TryParse(_operandConfiguration.Text, out var editing) || editing < 1 || editing > state.Count)
            _operandConfiguration.Text = (state.ActiveIndex + 1).ToString(CultureInfo.InvariantCulture);
        _refreshingOperandTable = false;
        LoadOperandValue();
        RefreshMatrixHeader();
        FitOperandGridToColumns();
    }

    private void OnOperandGridLayoutUpdated(object? sender, EventArgs args) => FitOperandGridToColumns();

    private void FitOperandGridToColumns()
    {
        if (_disposed || _operandGrid.Columns.Count == 0) return;
        var width = _operandGrid.Columns.Where(column => column.IsVisible).Sum(column =>
            double.IsFinite(column.ActualWidth) && column.ActualWidth > 0 ? column.ActualWidth : column.Width.Value);
        // Keep the real scrollbar when needed, without painting a filler column
        // across the workspace. Narrow windows retain native horizontal scroll.
        var scrollbar = _operandGrid.GetVisualDescendants().OfType<ScrollBar>()
            .FirstOrDefault(bar => bar.Orientation == Orientation.Vertical && bar.IsVisible);
        width = Math.Ceiling(width + _operandGrid.BorderThickness.Left + _operandGrid.BorderThickness.Right
            + (scrollbar?.Bounds.Width ?? 0));
        if (double.IsFinite(width) && Math.Abs(_operandGrid.MaxWidth - width) > .5)
            _operandGrid.MaxWidth = Math.Max(1, width);
    }

    private void SetCellVariable(bool enabled)
    {
        var selected = SelectedOperand();
        var configuration = PositiveInteger(_operandConfiguration.Text, "配置号");
        if (_editingBinding != new MultiConfigurationOperandBindingDto(selected.Row!.Kind, selected.Row.SurfaceNumber, selected.Row.Parameter)
            || configuration != _editingConfiguration)
            throw new InvalidOperationException("请先选择有效单元格并还原输入，再设置变量。");
        _configurations.SetOperandVariable(selected.Row!.Number, configuration - 1, enabled, _operandRevision);
    }

    private void LoadOperandValue()
    {
        if (_operandDraft || _pickupDraft) return;
        if (_operandGrid.SelectedItem is not OperandDisplay selected) return;
        var editable = selected.Binding is not null;
        foreach (var control in _operandEditControls) ControlAvailability.Set(control, editable, "APER 为只读系统孔径，请在系统选项中修改。");
        foreach (var control in _operandBindingControls) ControlAvailability.Set(control, selected.Row is not null,
            editable ? "厚度差异尚未登记为操作数行；可新增相同类型和表面号后设置变量或拾取。" : "APER 为只读系统孔径，请在系统选项中修改。");
        foreach (var control in _operandNumericControls) ControlAvailability.Set(control,
            selected.Row is not null && (selected.Row.Kind != MultiConfigurationParameterKind.Material
                || control == _pickupSourceConfiguration || control.Name is "ClearMultiConfigurationPickup" or "ApplyThermalPickup"),
            selected.Row?.Kind == MultiConfigurationParameterKind.Material ? "材料行使用材料名称编辑。" :
            editable ? "厚度差异尚未登记为操作数行；可新增相同类型和表面号后设置变量或拾取。" : "APER 为只读系统孔径，请在系统选项中修改。");
        if (selected.Row?.Kind is MultiConfigurationParameterKind.PrimaryWavelength or MultiConfigurationParameterKind.StopSurface or MultiConfigurationParameterKind.FieldDefinition or MultiConfigurationParameterKind.AfocalImageSpace or MultiConfigurationParameterKind.ObjectSpaceTelecentric or MultiConfigurationParameterKind.ApodizationType or MultiConfigurationParameterKind.ApertureType or MultiConfigurationParameterKind.HideSurface or MultiConfigurationParameterKind.SkipRayDrawing)
            foreach (var control in _operandNumericControls.Where(c => c.Name is "SetMultiConfigurationVariable" or "ClearMultiConfigurationVariable"))
                ControlAvailability.Set(control, false, "离散系统行仅支持固定值或拾取。");
        _applyOperandValue!.Content = selected.Row?.Kind == MultiConfigurationParameterKind.Material ? "应用材料" : "应用数值";
        if (!int.TryParse(_operandConfiguration.Text, out var number) || number < 1 || number > selected.Values.Length)
        {
            _editingBinding = null;
            _loadingOperand = true;
            _operandValue.Text = string.Empty;
            _loadingOperand = false;
            return;
        }
        if (selected.Binding is null)
        {
            _editingBinding = null;
            _loadingOperand = true;
            _operandValueLabel.Text = "系统孔径（只读）";
            _operandValue.Text = selected.NumericValues[number - 1].ToString("G17", CultureInfo.InvariantCulture);
            _loadingOperand = false;
            return;
        }
        _operandValueLabel.Text = selected.Binding.Kind switch
        {
            MultiConfigurationParameterKind.Thickness => "厚度（mm）",
            MultiConfigurationParameterKind.Curvature => "曲率（mm⁻¹）",
            MultiConfigurationParameterKind.Conic => "圆锥系数",
            MultiConfigurationParameterKind.Material => "材料名称（空白为空气）",
            MultiConfigurationParameterKind.FieldX => "XFIE",
            MultiConfigurationParameterKind.FieldY => "YFIE",
            MultiConfigurationParameterKind.FieldWeight => "FLWT",
            MultiConfigurationParameterKind.Wavelength => "WAVE",
            MultiConfigurationParameterKind.WavelengthWeight => "WLWT",
            MultiConfigurationParameterKind.VignetteDecenterX => "FVDX",
            MultiConfigurationParameterKind.VignetteDecenterY => "FVDY",
            MultiConfigurationParameterKind.VignetteCompressionX => "FVCX",
            MultiConfigurationParameterKind.VignetteCompressionY => "FVCY",
            MultiConfigurationParameterKind.PrimaryWavelength => "PRWV",
            MultiConfigurationParameterKind.StopSurface => "STPS",
            MultiConfigurationParameterKind.FieldDefinition => "FLTP",
            MultiConfigurationParameterKind.AfocalImageSpace => "AFOC",
            MultiConfigurationParameterKind.ObjectSpaceTelecentric => "TELE",
            MultiConfigurationParameterKind.ApodizationType => "APDT",
            MultiConfigurationParameterKind.ApodizationFactor => "APDF",
            MultiConfigurationParameterKind.ApertureType => "SATP",
            MultiConfigurationParameterKind.HideSurface => "SDRW",
            MultiConfigurationParameterKind.SkipRayDrawing => "SRTS",
            MultiConfigurationParameterKind.Temperature => "TEMP",
            MultiConfigurationParameterKind.Pressure => "PRES",
            MultiConfigurationParameterKind.ChipZone => "CHZN",
            MultiConfigurationParameterKind.MechanicalSemiDiameter => "MCSD",
            MultiConfigurationParameterKind.ShapeCoefficient when selected.Row?.ParameterNumber is { } parameter => $"参数 {parameter}",
            MultiConfigurationParameterKind.ShapeCoefficient or MultiConfigurationParameterKind.GradientIndexCoefficient or MultiConfigurationParameterKind.ModelGlassCoefficient => $"系数 {selected.Binding.Parameter}",
            _ => "半口径（mm）"
        };
        if (selected.Row?.Units is { } units && !string.IsNullOrEmpty(units[number - 1]))
            _operandValueLabel.Text += $" ({units[number - 1]})";
        _editingBinding = selected.Binding; _editingConfiguration = number;
        _loadingOperand = true;
        _operandValue.Text = selected.Row?.TextValues is { } textValues ? textValues[number - 1]
            : selected.NumericValues[number - 1].ToString("G17", CultureInfo.InvariantCulture);
        LoadPickupFields(selected.Row?.Pickups[number - 1]);
        _loadingOperand = false;
    }

    internal static string OperandCode(MultiConfigurationOperandRowDto row) => row.Kind switch
    {
        MultiConfigurationParameterKind.Thickness => "THIC",
        MultiConfigurationParameterKind.Curvature => "CRVT",
        MultiConfigurationParameterKind.Conic => "CONN",
        MultiConfigurationParameterKind.SemiDiameter => "SDIA",
        MultiConfigurationParameterKind.Material => "GLSS",
        MultiConfigurationParameterKind.FieldX => "XFIE",
        MultiConfigurationParameterKind.FieldY => "YFIE",
        MultiConfigurationParameterKind.FieldWeight => "FLWT",
        MultiConfigurationParameterKind.Wavelength => "WAVE",
        MultiConfigurationParameterKind.WavelengthWeight => "WLWT",
        MultiConfigurationParameterKind.VignetteDecenterX => "FVDX",
        MultiConfigurationParameterKind.VignetteDecenterY => "FVDY",
        MultiConfigurationParameterKind.VignetteCompressionX => "FVCX",
        MultiConfigurationParameterKind.VignetteCompressionY => "FVCY",
        MultiConfigurationParameterKind.PrimaryWavelength => "PRWV",
        MultiConfigurationParameterKind.StopSurface => "STPS",
        MultiConfigurationParameterKind.FieldDefinition => "FLTP",
        MultiConfigurationParameterKind.AfocalImageSpace => "AFOC",
        MultiConfigurationParameterKind.ObjectSpaceTelecentric => "TELE",
        MultiConfigurationParameterKind.ApodizationType => "APDT",
        MultiConfigurationParameterKind.ApodizationFactor => "APDF",
        MultiConfigurationParameterKind.ApertureType => "SATP",
        MultiConfigurationParameterKind.HideSurface => "SDRW",
        MultiConfigurationParameterKind.SkipRayDrawing => "SRTS",
        MultiConfigurationParameterKind.Temperature => "TEMP",
        MultiConfigurationParameterKind.Pressure => "PRES",
        MultiConfigurationParameterKind.ChipZone => "CHZN",
        MultiConfigurationParameterKind.MechanicalSemiDiameter => "MCSD",
        MultiConfigurationParameterKind.ModelGlassCoefficient => $"GLAS {row.Parameter}",
        MultiConfigurationParameterKind.ShapeCoefficient when row.IsExtraData => "EDVA",
        _ => row.ParameterNumber.HasValue ? "PRAM" : $"PRAM {row.Parameter}"
    };
}

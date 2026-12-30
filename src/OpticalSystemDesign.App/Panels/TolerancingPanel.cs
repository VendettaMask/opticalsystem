using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using OpticalSystemDesign.App;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class TolerancingPanel : UserControl, IDisposable
{
    private static readonly System.Text.Json.JsonSerializerOptions ToleranceJsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    private readonly IOpticalDocumentService _documents;
    private readonly IPrescriptionService _prescription;
    private readonly ITolerancingService _tolerancing;
    private readonly IWorkspaceEventStream _events;
    private readonly ObservableCollection<ToleranceOperandEditorRow> _operands = new();
    private readonly HashSet<ToleranceOperandEditorRow> _trackedOperands = new();
    private readonly DataGrid _operandGrid = CreateGrid();
    private ToleranceOperandDto[] _copiedOperands = [];
    private readonly OperandRowAppearance _rowAppearance;
    private readonly ComboBox _criterion = Picker(0, Enum.GetValues<ToleranceCriterion>().Select(item => item.DisplayName()).ToArray());
    private readonly NumericUpDown _trials = Number(20, 0, 10_000, 20, 96);
    private readonly NumericUpDown _seed = Number(1234, 0, 2_000_000_000, 1, 104);
    private readonly NumericUpDown _compensationIterations = Number(3, 0, 500, 1, 96);
    private readonly NumericUpDown _yieldLimit = Number(0, 0, 1_000_000, 0.01m, 110);
    private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
    private readonly OperationStatusBar _operationStatus = new();
    private CancellationTokenSource? _runCancellation;
    private TolerancingResultDto? _lastResult;

    internal event EventHandler? ResultPresentationChanged;
    internal TolerancingResultDto? CurrentResult =>
        _lastResult is { } result && result.SourceRevision == _events.Revision ? result : null;
    internal ToleranceCriterion ResultCriterion { get; private set; }
    private double _resultYieldLimit;
    internal string ResultMessage => _summary.Text ?? "";
    private ToleranceAnalysisMode _analysisMode = ToleranceAnalysisMode.Sensitivity;
    private int _polynomialTerms;
    private ToleranceCacheMode _cacheMode;
    private ToleranceDistribution? _distributionOverride;
    private int _maxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount);
    private int _worstSensitivityCount;
    private bool _showMonteCarloTrials = true;
    private double _inverseValue = 0.05;
    private ToleranceMtfSettingsDto _mtfSettings = new();
    private ToleranceEvaluationSettingsDto? _evaluation;
    private ToleranceCompensationAlgorithm _compensationAlgorithm;
    private readonly IMultiConfigurationService? _multiConfiguration;
    private ToleranceConfigurationSettingsDto? _configurationSettings;
    private IReadOnlyList<ToleranceStageObjectiveDto>? _stageObjectives;
    private ToleranceMeritTableDto? _meritTable;
    private IReadOnlyList<ToleranceCompensatorDto> _additionalCompensators = Array.Empty<ToleranceCompensatorDto>();
    private int _generation;
    private string? _currentTolerancePath;
    private bool _hasUnsavedChanges;
    private bool _suppressDirtyTracking;
    private bool _disposed;

    public TolerancingPanel(
        IOpticalDocumentService documents,
        IPrescriptionService prescription,
        ITolerancingService tolerancing,
        IWorkspaceEventStream events, IMultiConfigurationService? multiConfiguration = null)
    {
        _documents = documents;
        _prescription = prescription;
        _tolerancing = tolerancing;
        _events = events;
        _multiConfiguration = multiConfiguration;
        _operands.CollectionChanged += OnOperandsCollectionChanged;
        _rowAppearance = new(_operandGrid);
        ConfigureGrids();

        var wizardButton = CommandButton("tolerance-wizard", "公差向导");
        wizardButton.Click += async (_, _) => await ShowWizardAsync();
        OperandRowContextMenu.Attach(_operandGrid, _events, item => (item as ToleranceOperandEditorRow)?.Index,
            insert: index => InsertOperand(index), delete: RemoveOperands,
            copy: indices => _copiedOperands = indices.Select(i => _operands[i].ToDto()).ToArray(),
            paste: indices => InsertOperand(indices.Length == 0 ? 0 : indices[^1] + 1, _copiedOperands),
            pasteCount: _ => _copiedOperands.Length, isEmpty: () => _operands.Count == 0,
            rowClipboardShortcuts: true);
        var addButton = CommandButton("action-add", "添加");
        addButton.Click += (_, _) => AddOperand();
        var removeButton = CommandButton("action-delete", "删除");
        removeButton.Click += (_, _) => RemoveSelected();
        var validateButton = CommandButton("action-accept", "验证");
        validateButton.Click += async (_, _) => await ValidateWithDialogAsync(showSuccess: true);
        var saveButton = CommandButton("file-save", "保存公差");
        saveButton.Click += async (_, _) => await SaveToleranceFileAsync();
        var loadButton = CommandButton("file-open", "载入公差");
        loadButton.Click += async (_, _) => await LoadToleranceFileAsync();
        var scriptButton = CommandButton("file-open", "导入 TSC");
        scriptButton.Click += async (_, _) => await ImportToleranceScriptAsync();
        var allocationButton = CommandButton("tolerance-wizard", "公差成本分配");
        allocationButton.Click += async (_, _) => await ShowAllocationAsync();
        var exportButton = CommandButton("file-export-report", "导出报告");
        exportButton.Click += async (_, _) => await ExportReportAsync();
        _saveWorstSample.IsEnabled = false;
        _saveWorstSample.Click += async (_, _) => await SaveWorstSampleAsync();
        var toolbar = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 0, 8),
            Children =
            {
                wizardButton, addButton, removeButton, validateButton,
                saveButton, loadButton, scriptButton, allocationButton, exportButton, _saveWorstSample, CreateOpenSampleButton(), _operationStatus
            }
        };

        var content = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,*,Auto"),
            RowSpacing = 4,
            Margin = new Thickness(12)
        };
        content.Children.Add(toolbar);
        var work = _operationStatus.WithProgress(_operandGrid, "公差分析");
        Grid.SetRow(work, 1);
        content.Children.Add(work);
        var summaryBorder = new Border
        {
            Padding = new Thickness(10, 8),
            BorderThickness = new Thickness(1, 0, 0, 0),
            Child = _summary
        };
        summaryBorder.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        // The results viewer still reads ResultMessage while the editor shows the same phase on the card.
        ResultPresentationChanged += (_, _) => summaryBorder.IsVisible = _operationStatus.Kind != OperationStatusKind.Running;
        Grid.SetRow(summaryBorder, 2);
        content.Children.Add(summaryBorder);
        Content = content;

        _events.Changed += OnWorkspaceChanged;
        _surfaceKeys = _tolerancing.GetSurfaceKeys();
        LoadInitialOperands();
        AttachDirtyTracking();
        _hasUnsavedChanges = false;
    }

    internal bool HasUnsavedChanges => _hasUnsavedChanges;

    internal Task<bool> TrySaveChangesAsync(TopLevel owner) => SaveToleranceFileAsync(owner);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _generation++;
        _events.Changed -= OnWorkspaceChanged;
        _operands.CollectionChanged -= OnOperandsCollectionChanged;
        foreach (var operand in _trackedOperands)
        {
            operand.PropertyChanged -= OnOperandPropertyChanged;
        }
        _trackedOperands.Clear();

        _runCancellation?.Cancel();
        _runCancellation?.Dispose();
        _operationStatus.Dispose();
        _rowAppearance.Dispose();
    }

    private void ConfigureGrids()
    {
        _operandGrid.Columns.Add(new DataGridTextColumn { Header = "#", Binding = new Binding(nameof(ToleranceOperandEditorRow.Index)), Width = Pixels(46), IsReadOnly = true });
        _operandGrid.Columns.Add(new DataGridCheckBoxColumn { Header = "启用", Binding = TwoWay(nameof(ToleranceOperandEditorRow.Enabled)), Width = Pixels(56) });
        _operandGrid.Columns.Add(CreateTypeColumn());
        _operandGrid.Columns.Add(new DataGridTextColumn { Header = "表面", Binding = TwoWay(nameof(ToleranceOperandEditorRow.SurfaceNumber)), Width = Pixels(62) });
        _operandGrid.Columns.Add(new DataGridTextColumn { Header = "终止面", Binding = TwoWay(nameof(ToleranceOperandEditorRow.EndSurfaceNumber)), Width = Pixels(72) });
        _operandGrid.Columns.Add(new DataGridTextColumn { Header = "参数", Binding = TwoWay(nameof(ToleranceOperandEditorRow.ParameterIndex)), Width = Pixels(62) });
        _operandGrid.Columns.Add(new DataGridTextColumn { Header = "最小偏差", Binding = TwoWay(nameof(ToleranceOperandEditorRow.Minimum)), Width = Pixels(110) });
        _operandGrid.Columns.Add(new DataGridTextColumn { Header = "最大偏差", Binding = TwoWay(nameof(ToleranceOperandEditorRow.Maximum)), Width = Pixels(110) });
        _operandGrid.Columns.Add(CreateStatisticsColumn());
        _operandGrid.Columns.Add(CreateFreezeColumn());
        AddSurfaceFormColumns();
        _operandGrid.Columns.Add(new DataGridTextColumn { Header = "备注", Binding = TwoWay(nameof(ToleranceOperandEditorRow.Comment)), MinWidth = 92, Width = new DataGridLength(1, DataGridLengthUnitType.Star) });
        // Keep the star-sized comment column from squeezing pickers and numeric fields into slivers.
        foreach (var column in _operandGrid.Columns.Where(c => c.Width.UnitType == DataGridLengthUnitType.Pixel))
        {
            var minimum = Math.Min(column.Width.Value, 90);
            if (!(column.MinWidth >= minimum)) column.MinWidth = minimum;
        }
        _operandGrid.ItemsSource = _operands;
    }

    private void AttachDirtyTracking()
    {
        _criterion.SelectionChanged += (_, _) => MarkDirty();
        _trials.ValueChanged += (_, _) => MarkDirty();
        _seed.ValueChanged += (_, _) => MarkDirty();
        _compensationIterations.ValueChanged += (_, _) => MarkDirty();
        _yieldLimit.ValueChanged += (_, _) => MarkDirty();
    }

    private void MarkDirty()
    {
        if (!_suppressDirtyTracking)
        {
            _hasUnsavedChanges = true;
            if (_lastResult is not null || _operationStatus.Kind == OperationStatusKind.Running)
            {
                _runCancellation?.Cancel();
                _generation++;
                InvalidateResults("公差数据或运行设置已修改，请重新运行。");
            }
        }
    }

    private void OnOperandsCollectionChanged(object? sender, NotifyCollectionChangedEventArgs args)
    {
        RefreshStatisticsSources();
        RefreshSurfaceFormColumns(args.Action == NotifyCollectionChangedAction.Add
            ? args.NewItems!.Cast<ToleranceOperandEditorRow>() : null);
        if (args.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var operand in _trackedOperands)
            {
                operand.PropertyChanged -= OnOperandPropertyChanged;
            }

            _trackedOperands.Clear();
            foreach (var operand in _operands)
            {
                operand.PropertyChanged += OnOperandPropertyChanged;
                _trackedOperands.Add(operand);
            }

            MarkDirty();
            return;
        }

        if (args.OldItems is not null)
        {
            foreach (ToleranceOperandEditorRow operand in args.OldItems)
            {
                operand.PropertyChanged -= OnOperandPropertyChanged;
                _trackedOperands.Remove(operand);
            }
        }

        if (args.NewItems is not null)
        {
            foreach (ToleranceOperandEditorRow operand in args.NewItems)
            {
                operand.PropertyChanged += OnOperandPropertyChanged;
                _trackedOperands.Add(operand);
            }
        }

        MarkDirty();
    }

    private void RefreshStatisticsSources()
    {
        ToleranceOperandEditorRow? control = null;
        foreach (var row in _operands)
        {
            row.SetStatisticsSource(control);
            if (row.Enabled && row.Kind == ToleranceOperandKind.Statistics) control = row;
        }
    }

    private void OnOperandPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(ToleranceOperandEditorRow.StatisticsCell)) return;
        if (args.PropertyName == nameof(ToleranceOperandEditorRow.Kind)
            || (sender is ToleranceOperandEditorRow { Kind: ToleranceOperandKind.Statistics }
                && args.PropertyName is nameof(ToleranceOperandEditorRow.Enabled) or nameof(ToleranceOperandEditorRow.Distribution)
                    or nameof(ToleranceOperandEditorRow.ParameterIndex)))
            RefreshStatisticsSources();
        if (args.PropertyName is nameof(ToleranceOperandEditorRow.Kind) or nameof(ToleranceOperandEditorRow.IsoUnit))
            RefreshSurfaceFormColumns();
        if (args.PropertyName != nameof(ToleranceOperandEditorRow.Index))
        {
            MarkDirty();
        }
    }

    private bool CommitOperandEdit()
    {
        if (_operandGrid.CommitEdit(DataGridEditingUnit.Cell, true)
            && _operandGrid.CommitEdit(DataGridEditingUnit.Row, true)) return true;
        _summary.Text = UiLocalization.Text("请先修正公差表中的输入，或按 Esc 还原。");
        return false;
    }

    private async Task ShowWizardAsync()
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        var settings = await new ToleranceWizardWindow(_prescription).ShowDialog<ToleranceWizardSettingsDto?>(owner);
        if (settings is not null)
        {
            ApplyWizardSettings(settings);
        }
    }

    internal void ApplyWizardSettings(ToleranceWizardSettingsDto settings)
    {
        var generated = _tolerancing.GenerateWizard(settings);
        if (settings.ReplaceExisting)
        {
            _operands.Clear();
        }

        foreach (var operand in generated)
        {
            _operands.Add(new ToleranceOperandEditorRow(operand with { Index = _operands.Count + 1 }));
        }

        Renumber();
        _operandGrid.SelectedItem = _operands.FirstOrDefault();
        _summary.Text = $"公差向导已生成 {generated.Count} 个操作数。";
    }

    private void AddOperand() => InsertOperand(_operands.Count);

    private void InsertOperand(int index, ToleranceOperandDto[]? copies = null)
    {
        if (_disposed || !CommitOperandEdit()) return;
        var surface = (_operandGrid.SelectedItem as ToleranceOperandEditorRow)?.SurfaceNumber
            ?? Math.Min(1, Math.Max(0, _prescription.GetSurfaces().Count - 1));
        var sources = copies ?? [new ToleranceOperandDto(
            index + 1,
            true,
            ToleranceOperandKind.Thickness,
            surface,
            -0.05,
            0.05,
            ToleranceDistribution.Normal,
            "手动添加")];
        var inserted = sources.Select((source, offset) =>
            new ToleranceOperandEditorRow(source with { Index = index + offset + 1 })).ToArray();
        for (var i = 0; i < inserted.Length; i++) _operands.Insert(index + i, inserted[i]);
        for (var i = index + inserted.Length; i < _operands.Count; i++) _operands[i].Index = i + 1;
        OperandRowContextMenu.SelectRows(_operandGrid, inserted);
        _operandGrid.ScrollIntoView(inserted[0], null);
    }

    private void RemoveSelected() => RemoveOperands(_operandGrid.SelectedItems.OfType<ToleranceOperandEditorRow>()
        .Select(row => row.Index - 1).Order().ToArray());

    private void RemoveOperands(int[] indices)
    {
        if (_disposed || indices.Length == 0) return;
        for (var i = indices.Length - 1; i >= 0; i--) _operands.RemoveAt(indices[i]);
        Renumber();
        _operandGrid.SelectedIndex = Math.Min(indices[0], _operands.Count - 1);
    }

    private async Task<bool> ValidateWithDialogAsync(bool showSuccess, TopLevel? owner = null)
    {
        if (!CommitOperandEdit()) return false;
        if (Validate(showSuccess)) return true;
        if ((TopLevel.GetTopLevel(this) ?? owner) is Window window)
            await ShowToleranceErrorAsync(window, "公差数据验证失败", _summary.Text ?? "");
        return false;
    }

    private static Task ShowToleranceErrorAsync(Window owner, string title, string message)
    {
        var close = new Button
        {
            Content = UiLocalization.Text("关闭"), MinWidth = 88, HorizontalAlignment = HorizontalAlignment.Right,
            IsDefault = true, IsCancel = true
        };
        var heading = new TextBlock { Text = UiLocalization.Text(title), FontWeight = FontWeight.SemiBold };
        heading.Classes.Add("section-title");
        var details = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            Content = new SelectableTextBlock { Text = message, TextWrapping = TextWrapping.Wrap }
        };
        var dialog = new Window
        {
            Title = UiLocalization.Text(title), Width = 560, Height = 270, MinWidth = 340, MinHeight = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new Grid
            {
                Margin = new Thickness(20), RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 12,
                Children = { heading, details, close }
            }
        };
        Grid.SetRow(details, 1);
        Grid.SetRow(close, 2);
        ThemeChrome.ApplyDialogDecoration(dialog);
        close.Click += (_, _) => dialog.Close();
        return dialog.ShowDialog(owner);
    }

    private bool Validate(bool showSuccess)
    {
        var rows = _operands.Select(row => row.ToDto()).ToArray();
        var result = _configurationSettings is { Scope: not ToleranceConfigurationScope.Current } || _stageObjectives is { Count: > 0 }
            || (ToleranceCriterion)_criterion.SelectedIndex == ToleranceCriterion.SystemMerit
            ? _tolerancing.ValidateStudy(CreateRequest(CurrentRunOptions(), rows)) : _tolerancing.ValidateOperands(rows);
        if (!result.IsValid)
        {
            _operationStatus.MarkFailed("公差数据验证失败");
            _summary.Text = string.Join(Environment.NewLine, result.Messages);
            return false;
        }

        if (showSuccess && _operationStatus.Kind != OperationStatusKind.Running)
        {
            _operationStatus.MarkSynced("验证通过");
            _summary.Text = $"验证通过，{_operands.Count(row => row.Enabled && row.Kind is not (ToleranceOperandKind.Compensator or ToleranceOperandKind.ParameterCompensator or ToleranceOperandKind.TestWavelength or ToleranceOperandKind.Statistics or ToleranceOperandKind.MechanicalPivot or ToleranceOperandKind.RandomSeed))} 个公差，"
                + $"{_operands.Count(row => row.Enabled && row.Kind.IsCompensator())} 个补偿器。"
                + string.Join("", result.Warnings.Select(w => Environment.NewLine + w));
        }

        return true;
    }

    public async Task<bool> ShowAnalysisDialogAsync(Window owner)
    {
        if (_operationStatus.Kind == OperationStatusKind.Running) return false;
        var window = new TolerancingRunWindow(CurrentRunOptions(), _prescription.GetFields(),
            _prescription.GetSurfaces(), _prescription.GetWavelengths(), _multiConfiguration?.GetRows(),
            _multiConfiguration?.GetOperandRows(), _tolerancing.CaptureMeritTable);
        var options = await window.ShowDialog<TolerancingRunOptions?>(owner);
        if (options is null)
        {
            return false;
        }

        _analysisMode = options.Mode;
        _polynomialTerms = options.PolynomialTerms;
        _criterion.SelectedIndex = (int)options.Criterion;
        _trials.Value = options.MonteCarloRuns;
        _seed.Value = options.Seed;
        _compensationIterations.Value = options.CompensationIterations;
        _yieldLimit.Value = ToDecimal(options.YieldLimit);
        _distributionOverride = options.DistributionOverride;
        _maxDegreeOfParallelism = options.MaxDegreeOfParallelism;
        _worstSensitivityCount = options.WorstSensitivityCount;
        _showMonteCarloTrials = options.ShowMonteCarloTrials;
        _inverseValue = options.InverseValue;
        _evaluation = options.Evaluation;
        _cacheMode = options.Cache;
        _mtfSettings = options.MtfSettings ?? new();
        _compensationAlgorithm = options.CompensationAlgorithm;
        _additionalCompensators = options.AdditionalCompensators ?? Array.Empty<ToleranceCompensatorDto>();
        _configurationSettings = options.ConfigurationSettings;
        _stageObjectives = options.StageObjectives;
        _meritTable = options.MeritTable;
        MarkDirty();
        if (window.ApplyOnly) return false;
        try { return await RunAsync(options); }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or NotSupportedException)
        {
            if (!_disposed && owner.IsVisible)
                await ShowToleranceErrorAsync(owner, "公差分析失败", error.Message);
            return false;
        }
    }

    private TolerancingRunOptions CurrentRunOptions() => new(
        _analysisMode,
        (ToleranceCriterion)_criterion.SelectedIndex,
        IntValue(_trials, 20),
        IntValue(_seed, 1234),
        IntValue(_compensationIterations, 3),
        _maxDegreeOfParallelism,
        DoubleValue(_yieldLimit, 0),
        _distributionOverride,
        _worstSensitivityCount,
        _showMonteCarloTrials,
        _inverseValue, _mtfSettings, _compensationAlgorithm, _additionalCompensators, _configurationSettings, _stageObjectives, _meritTable,
        _polynomialTerms, _evaluation, _cacheMode);

    private static TolerancingRequestDto CreateRequest(TolerancingRunOptions options, IReadOnlyList<ToleranceOperandDto> rows) => new(
        rows.FirstOrDefault(row => row.Enabled)?.SurfaceNumber ?? 1, 0, 0,
        options.MonteCarloRuns, options.Seed, options.CompensationIterations, rows,
        options.Criterion, options.YieldLimit, options.MaxDegreeOfParallelism, options.Mode,
        options.InverseValue, options.MtfSettings, options.CompensationAlgorithm, options.AdditionalCompensators,
        options.ConfigurationSettings, options.StageObjectives, options.MeritTable,
        options.PolynomialTerms, options.Evaluation, options.Cache);

    internal async Task<bool> RunAsync(TolerancingRunOptions options)
    {
        if (_disposed || _operationStatus.Kind == OperationStatusKind.Running) return false;
        if (!CommitOperandEdit()) return false;
        if (options.ConfigurationSettings is null && !Validate(showSuccess: false))
        {
            throw new InvalidOperationException(_summary.Text ?? "公差数据验证失败。");
        }

        if (options.Mode == ToleranceAnalysisMode.SkipSensitivity
            && options.MonteCarloRuns == 0)
        {
            throw new InvalidOperationException("当前设置同时跳过灵敏度且 Monte Carlo 次数为 0，没有可执行的公差分析。");
        }

        _runCancellation?.Cancel();
        _runCancellation?.Dispose();
        _runCancellation = new CancellationTokenSource();
        var cancellationToken = _runCancellation.Token;
        var generation = ++_generation;
        _summary.Text = options.Mode == ToleranceAnalysisMode.SkipSensitivity
            ? "正在运行 Monte Carlo 公差分析…"
            : options.Mode is ToleranceAnalysisMode.InverseLimit or ToleranceAnalysisMode.InverseIncrement
                ? "正在反求并验证公差范围…"
            : options.MonteCarloRuns == 0
                ? "正在运行灵敏度公差分析…"
                : "正在运行灵敏度和 Monte Carlo 公差分析…";
        _operationStatus.Start(_summary.Text, _runCancellation.Cancel);
        ResultPresentationChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            var rows = _operands.Select(row => row.ToDto()).ToArray();
            if (options.DistributionOverride is { } distribution)
            {
                rows = rows.Select(row => row.Kind.IsCompensator() || row.Kind.UsesIsoUnits()
                    ? row
                    : row with { Distribution = distribution, DistributionTable = null, NormalSigmaSpan = 2,
                        ParameterIndex = row.Kind == ToleranceOperandKind.Statistics ? 2 : row.ParameterIndex }).ToArray();
            }

            var result = await _tolerancing.RunAsync(CreateRequest(options, rows), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (_disposed || generation != _generation)
            {
                return false;
            }

            if (result.SourceRevision != _events.Revision)
            {
                InvalidateResults(
                    "公差分析使用的系统版本已经过期，结果未显示。");
                return false;
            }

            if (options.Mode != ToleranceAnalysisMode.SkipSensitivity
                && result.SensitivityRows.Count == 0)
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(result.Details)
                        ? "灵敏度分析未生成结果。"
                        : result.Details);
            }

            if (options.Mode is ToleranceAnalysisMode.InverseLimit or ToleranceAnalysisMode.InverseIncrement)
            {
                if (result.AdjustedOperands is null || result.InverseRows is not { Count: > 0 })
                {
                    throw new InvalidOperationException("反向灵敏度未返回调整后的公差范围。");
                }

                ApplyInverseOperands(result.AdjustedOperands);
                if (_configurationSettings is not null && result.AdjustedMceRows is { } mce)
                    _configurationSettings = _configurationSettings with { MceRows = mce };
            }

            if (options.MonteCarloRuns > 0 && result.TrialRows.Count == 0)
            {
                throw new InvalidOperationException(
                    string.IsNullOrWhiteSpace(result.Details)
                        ? "Monte Carlo 分析未生成试验结果。"
                        : result.Details);
            }

            _summary.Text = $"{result.Summary}    {result.Details}";
            _operationStatus.MarkSynced("公差分析完成");
            _lastResult = result;
            ResultCriterion = options.Criterion;
            _resultYieldLimit = options.YieldLimit;
            _saveWorstSample.IsEnabled = result.WorstSample is not null;
            ResultPresentationChanged?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch (OperationCanceledException)
        {
            if (!_disposed && generation == _generation)
            {
                _operationStatus.MarkStale("公差分析已取消");
                _summary.Text = "公差分析已取消。";
                ResultPresentationChanged?.Invoke(this, EventArgs.Empty);
            }

            return false;
        }
        catch (Exception exception)
        {
            if (!_disposed && generation == _generation)
            {
                _operationStatus.MarkFailed($"公差分析失败：{exception.Message}");
                _summary.Text = $"公差分析失败：{exception.Message}";
                ResultPresentationChanged?.Invoke(this, EventArgs.Empty);
            }

            throw;
        }
    }

    private void ApplyInverseOperands(IReadOnlyList<ToleranceOperandDto> adjustedOperands)
    {
        var adjustedByIndex = adjustedOperands.ToDictionary(operand => operand.Index);
        _suppressDirtyTracking = true;
        try
        {
            foreach (var row in _operands)
            {
                if (!adjustedByIndex.TryGetValue(row.Index, out var adjusted))
                {
                    continue;
                }

                row.Minimum = adjusted.Minimum;
                row.Maximum = adjusted.Maximum;
            }
        }
        finally
        {
            _suppressDirtyTracking = false;
        }

        _hasUnsavedChanges = true;
    }

    private void OnWorkspaceChanged(object? sender, WorkspaceChangedEventArgs args)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            InvalidateForWorkspaceChange(args);
            return;
        }

        Dispatcher.UIThread.Post(() => InvalidateForWorkspaceChange(args));
    }

    private void InvalidateForWorkspaceChange(WorkspaceChangedEventArgs args)
    {
        if (_disposed)
        {
            return;
        }

        _generation++;
        _runCancellation?.Cancel();
        InvalidateResults("当前系统已改变，之前的公差分析结果已作废。");
        if (args.Category == WorkspaceChangeCategory.Document && args.FileSwitched)
        {
            _surfaceKeys = _tolerancing.GetSurfaceKeys();
            _deletedSurfaceKeys.Clear();
            ResetToleranceDocument();
        }
        else UpdateSurfaceReferences();
    }

    private void LoadInitialOperands()
    {
        var table = _tolerancing.GetImportedTable();
        var imported = table.Operands;
        _configurationSettings = table.ConfigurationSettings;
        if (imported.Count == 0 && _configurationSettings is null)
        {
            AddOperand();
            _summary.Text = "已为当前光学系统创建新的公差数据。";
            return;
        }
        foreach (var row in imported) _operands.Add(new ToleranceOperandEditorRow(row));
        _operandGrid.SelectedItem = _operands.FirstOrDefault();
        _summary.Text = UiLocalization.Format("已导入 {0} 行公差数据，未映射并停用 {1} 行。",
            imported.Count, imported.Count(r => r.Kind == ToleranceOperandKind.Unmapped));
        if (_configurationSettings?.MceRows is { Count: > 0 } cells)
        {
            _summary.Text += Environment.NewLine + UiLocalization.Format("已导入 {0} 行多配置公差，请在分析设置中检查。", cells.Count);
            return;
        }
        var validation = _tolerancing.ValidateOperands(imported);
        foreach (var message in validation.Messages.Concat(validation.Warnings))
            _summary.Text += Environment.NewLine + message;
    }

    private void ResetToleranceDocument()
    {
        _copiedOperands = [];
        _suppressDirtyTracking = true;
        try
        {
            _currentTolerancePath = null;
            _operands.Clear();
            LoadInitialOperands();
            _criterion.SelectedIndex = 0;
            _trials.Value = 20;
            _seed.Value = 1234;
            _compensationIterations.Value = 3;
            _yieldLimit.Value = 0;
            _evaluation = null;
            _cacheMode = ToleranceCacheMode.RecomputeAll;
            _mtfSettings = new();
            _compensationAlgorithm = ToleranceCompensationAlgorithm.DampedLeastSquares;
            _additionalCompensators = Array.Empty<ToleranceCompensatorDto>();
            _stageObjectives = null;
            _meritTable = null;
            _analysisMode = ToleranceAnalysisMode.Sensitivity;
            _polynomialTerms = 0;
            _inverseValue = 0.05;
            _distributionOverride = null;
            _operandGrid.SelectedItem = _operands.FirstOrDefault();
            _hasUnsavedChanges = false;
        }
        finally
        {
            _suppressDirtyTracking = false;
        }
    }

    private void InvalidateResults(string message)
    {
        if (_lastResult is null && _operationStatus.Kind == OperationStatusKind.Idle)
        {
            return;
        }

        _lastResult = null;
        _saveWorstSample.IsEnabled = false;
        _summary.Text = message;
        _operationStatus.MarkStale("结果已过期，请重新运行");
        ResultPresentationChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task<bool> SaveToleranceFileAsync(TopLevel? owner = null)
    {
        try
        {
            if (!await ValidateWithDialogAsync(showSuccess: false, owner))
            {
                return false;
            }

            var path = _currentTolerancePath;
            if (string.IsNullOrWhiteSpace(path))
            {
                var topLevel = TopLevel.GetTopLevel(this) ?? owner;
                if (topLevel is null)
                {
                    return false;
                }

                var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "保存公差数据",
                    SuggestedFileName = "tolerances.startol.json",
                    DefaultExtension = "json",
                    FileTypeChoices = new[]
                    {
                        new FilePickerFileType("STAR 公差数据") { Patterns = new[] { "*.startol.json", "*.json" } }
                    }
                });
                if (file is null)
                {
                    return false;
                }

                path = file.Path.LocalPath;
            }

            var document = BuildStudyFile();
            var json = System.Text.Json.JsonSerializer.Serialize(
                document,
                ToleranceJsonOptions);
            var fullPath = Path.GetFullPath(path);
            await BoundedApplicationFile.WriteAllTextAtomicAsync(
                fullPath,
                json,
                BoundedApplicationFile.MaximumSettingsBytes,
                "Tolerance data");

            _currentTolerancePath = fullPath;
            _hasUnsavedChanges = false;
            _summary.Text = "公差数据已保存。";
            return true;
        }
        catch (Exception exception)
        {
            _summary.Text = $"保存公差数据失败：{exception.Message}";
            return false;
        }
    }

    private async Task LoadToleranceFileAsync()
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is not Window owner)
            {
                return;
            }

            if (!await UnsavedChangesGuard.CanContinueAsync(
                    _hasUnsavedChanges,
                    () => new UnsavedChangesWindow("载入另一份公差数据")
                        .ShowDialog<UnsavedChangesChoice>(owner),
                    () => SaveToleranceFileAsync(owner)))
            {
                return;
            }

            var files = await owner.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "载入公差数据",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("STAR 公差数据") { Patterns = new[] { "*.startol.json", "*.json" } },
                    new FilePickerFileType("Zemax TOL") { Patterns = ["*.tol", "*.TOL"] }
                }
            });
            if (files.Count == 0)
            {
                return;
            }

            var path = files[0].Path.LocalPath;
            if (Path.GetExtension(path).Equals(".tol", StringComparison.OrdinalIgnoreCase))
            {
                var table = await _tolerancing.ReadTableWithConfigurationsAsync(path);
                var rows = table.Operands;
                if (rows.Count == 0 && table.ConfigurationSettings is null) throw new InvalidDataException("TOL 中没有公差操作数。");
                var replacements = rows.Select(row => new ToleranceOperandEditorRow(row)).ToArray();
                _suppressDirtyTracking = true;
                try
                {
                    _operands.Clear();
                    foreach (var row in replacements) _operands.Add(row);
                    Renumber();
                    _operandGrid.SelectedItem = _operands.FirstOrDefault();
                    if (table.ConfigurationSettings is not null) _configurationSettings = table.ConfigurationSettings;
                    else if (_configurationSettings?.MceRows is { Count: > 0 })
                        _configurationSettings = _configurationSettings with { MceRows = null };
                    // Imported records are a new editable study. Never write JSON back to a TOL source.
                    _currentTolerancePath = null;
                }
                finally { _suppressDirtyTracking = false; }
                MarkDirty();
                _summary.Text = $"已导入 {rows.Count} 项，未映射 {rows.Count(row => !row.Enabled)} 项。";
                if (table.ConfigurationSettings?.MceRows is { Count: > 0 } cells)
                    _summary.Text += Environment.NewLine + UiLocalization.Format("已导入 {0} 行多配置公差，请在分析设置中检查。", cells.Count);
                return;
            }

            var json = await BoundedApplicationFile.ReadAllTextAsync(
                files[0].Path.LocalPath,
                BoundedApplicationFile.MaximumSettingsBytes,
                "Tolerance settings");
            var document = ParseStudyFile(json);

            _suppressDirtyTracking = true;
            try
            {
                _operands.Clear();
                foreach (var operand in document.Operands)
                {
                    _operands.Add(new ToleranceOperandEditorRow(operand));
                }

                Renumber();
                _criterion.SelectedIndex = (int)document.Criterion;
                _trials.Value = document.Trials;
                _seed.Value = document.Seed;
                _compensationIterations.Value = document.CompensationIterations;
                _yieldLimit.Value = ToDecimal(document.YieldLimit);
                _analysisMode = document.Mode;
                _polynomialTerms = document.PolynomialTerms;
                _inverseValue = document.InverseValue;
                _distributionOverride = document.DistributionOverride;
                _maxDegreeOfParallelism = Math.Clamp(
                    document.MaxDegreeOfParallelism,
                    1,
                    Math.Max(1, Environment.ProcessorCount));
                _worstSensitivityCount = document.WorstSensitivityCount;
                _showMonteCarloTrials = document.ShowMonteCarloTrials;
                _evaluation = document.Evaluation;
                _cacheMode = document.Cache;
                _mtfSettings = document.MtfSettings ?? new();
                _compensationAlgorithm = document.CompensationAlgorithm;
                _additionalCompensators = document.AdditionalCompensators ?? Array.Empty<ToleranceCompensatorDto>();
                _configurationSettings = document.ConfigurationSettings;
                _stageObjectives = document.StageObjectives;
                _meritTable = document.MeritTable;
                _operandGrid.SelectedItem = _operands.FirstOrDefault();
                _currentTolerancePath = Path.GetFullPath(files[0].Path.LocalPath);
                _hasUnsavedChanges = false;
            }
            finally
            {
                _suppressDirtyTracking = false;
            }
            InvalidateResults("已载入新的公差定义，请重新运行。");
            _summary.Text = $"已载入 {_operands.Count} 个公差操作数。";
        }
        catch (Exception exception)
        {
            _summary.Text = $"载入公差数据失败：{exception.Message}";
            if (TopLevel.GetTopLevel(this) is Window window)
                await ShowToleranceErrorAsync(window, "载入公差数据失败", exception.Message);
        }
    }

    private async Task ExportReportAsync()
    {
        if (!CommitOperandEdit()) return;
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null)
            {
                return;
            }

            if (_lastResult is { } result && ToleranceScriptFiles.HasFiles(result))
            {
                var archive = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = "导出公差报告与脚本文件",
                    SuggestedFileName = "tolerance-report.zip",
                    DefaultExtension = "zip",
                    FileTypeChoices = [new FilePickerFileType("ZIP") { Patterns = ["*.zip"] }]
                });
                if (archive is null || !ReferenceEquals(result, _lastResult)) return;
                var report = BuildToleranceReportText();
                var path = archive.Path.LocalPath;
                await Task.Run(() => BoundedApplicationFile.WriteAtomic(path, BoundedApplicationFile.MaximumExportBytes,
                    "Tolerance report", stream => ToleranceScriptFiles.WriteArchive(stream, report, result)));
                _summary.Text = "公差分析报告已导出。";
                return;
            }
            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "导出公差分析报告",
                SuggestedFileName = "tolerance-report.txt",
                DefaultExtension = "txt",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("文本报告") { Patterns = new[] { "*.txt" } }
                }
            });
            if (file is null)
            {
                return;
            }

            await BoundedApplicationFile.WriteAllTextAtomicAsync(
                file.Path.LocalPath,
                BuildToleranceReportText(),
                BoundedApplicationFile.MaximumExportBytes,
                "Tolerance report");
            _summary.Text = "公差分析报告已导出。";
        }
        catch (Exception exception)
        {
            _summary.Text = $"导出公差报告失败：{exception.Message}";
        }
    }

    public string BuildToleranceReportText()
    {
        var document = _documents.GetSnapshot();
        var path = document.Path ?? document.Name;
        var surfaces = _prescription.GetSurfaces();
        var operands = _operands.Select(row => row.ToDto()).ToArray();
        var enabled = operands.Where(row => row.Enabled).ToArray();
        var builder = new StringBuilder();

        builder.AppendLine("公差数据概要");
        builder.AppendLine();
        builder.AppendLine($"文件 : {path}");
        builder.AppendLine("题目 :");
        builder.AppendLine($"日期 : {DateTime.Now:yyyy/M/d}");
        builder.AppendLine();
        builder.AppendLine("半径和厚度数据在毫米里。");
        builder.AppendLine("TFRN/TIRR 使用双程干涉条纹数，每行单独给出检测波长。");
        builder.AppendLine("表面全跳动公差（TIR）单位是：毫米。");
        builder.AppendLine("折射率和阿贝公差是无量纲的。");
        builder.AppendLine("表面和元件偏心单位：毫米。");
        builder.AppendLine("表面和元件倾斜单位：角度。");
        builder.AppendLine();
        builder.AppendLine("表面中心公差:");
        builder.AppendLine();
        builder.AppendLine(FixedColumns("表面", "半径", "最小公差", "最大公差", "TFRN", "TIRR", "圆锥系数", "厚度", "最小公差", "最大公差"));
        foreach (var surface in surfaces)
        {
            var radius = FindOperand(enabled, ToleranceOperandKind.Radius, surface.Number);
            var thickness = FindOperand(enabled, ToleranceOperandKind.Thickness, surface.Number);
            builder.AppendLine(FixedColumns(
                surface.Number.ToString(),
                FormatRadius(surface.Radius),
                FormatOperandMinimum(radius),
                FormatOperandMaximum(radius),
                FormatOperandRange(FindOperand(enabled, ToleranceOperandKind.FringePower, surface.Number)),
                FormatOperandRange(FindOperand(enabled, ToleranceOperandKind.FringeIrregularity, surface.Number)),
                FormatOperandRange(FindOperand(enabled, ToleranceOperandKind.Conic, surface.Number)),
                FormatNumber(surface.Thickness),
                FormatOperandMinimum(thickness),
                FormatOperandMaximum(thickness)));
        }

        builder.AppendLine();
        builder.AppendLine("表面偏心/倾斜公差:");
        builder.AppendLine();
        builder.AppendLine(FixedColumns("表面", "偏心 X", "偏心 Y", "偏心 R", "倾斜 X", "倾斜 Y", "不规则X", "不规则Y"));
        foreach (var surface in surfaces)
        {
            builder.AppendLine(FixedColumns(
                surface.Number.ToString(),
                FormatOperandRange(FindOperand(enabled, ToleranceOperandKind.DecenterX, surface.Number)),
                FormatOperandRange(FindOperand(enabled, ToleranceOperandKind.DecenterY, surface.Number)),
                "-",
                FormatOperandRange(FindOperand(enabled, ToleranceOperandKind.TiltX, surface.Number)),
                FormatOperandRange(FindOperand(enabled, ToleranceOperandKind.TiltY, surface.Number)),
                "-",
                "-"));
        }

        builder.AppendLine();
        builder.AppendLine("折射率/阿贝公差:");
        builder.AppendLine();
        builder.AppendLine(FixedColumns("表面", "材料", "折射率", "Abbe"));
        foreach (var surface in surfaces.Where(surface => !string.IsNullOrWhiteSpace(surface.Material)))
        {
            builder.AppendLine(FixedColumns(
                surface.Number.ToString(),
                surface.Material,
                FormatOperandRange(FindOperand(enabled, ToleranceOperandKind.RefractiveIndex, surface.Number)),
                FormatOperandRange(FindOperand(enabled, ToleranceOperandKind.AbbeNumber, surface.Number))));
        }

        builder.AppendLine();
        builder.AppendLine("公差操作数:");
        builder.AppendLine();
        builder.AppendLine(FixedColumns("#", "类型", "位置", "最小", "最大", "统计", "检测波长 (µm)", "面形参数", "标注"));
        double? testWave = null;
        ToleranceOperandDto? statisticsControl = null;
        foreach (var operand in operands)
        {
            if (operand.Kind == ToleranceOperandKind.TestWavelength && operand.Enabled) testWave = operand.Minimum;
            if (operand.Kind == ToleranceOperandKind.Statistics && operand.Enabled) statisticsControl = operand;
            var law = operand.Kind == ToleranceOperandKind.Statistics ? operand : statisticsControl ?? operand;
            builder.AppendLine(FixedColumns(
                operand.Index.ToString(),
                ToleranceOperandEditorRow.CodeFor(operand.Kind),
                ToleranceLocation(operand),
                FormatNumber(operand.Minimum),
                FormatNumber(operand.Maximum),
                operand.Kind is ToleranceOperandKind.TestWavelength or ToleranceOperandKind.Unmapped or ToleranceOperandKind.Compensator or ToleranceOperandKind.ParameterCompensator or ToleranceOperandKind.MechanicalPivot or ToleranceOperandKind.RandomSeed ? "-"
                    : operand.Kind.UsesIsoStatistics() ? ToleranceOperandEditorRow.IsoStatisticsText(operand.IsoStatistics)
                    : operand.Kind == ToleranceOperandKind.IsoPower ? "截断正态"
                    : ToleranceOperandEditorRow.DistributionName(_distributionOverride ?? law.Distribution,
                        _distributionOverride.HasValue ? 2 : law.Kind == ToleranceOperandKind.Statistics ? law.ParameterIndex : law.NormalSigmaSpan),
                operand.Kind == ToleranceOperandKind.TestWavelength ? FormatNumber(operand.Minimum)
                    : ToleranceOperandEditorRow.UsesFringes(operand.Kind, operand.IsoUnit)
                    ? FormatNumber(testWave ?? operand.TestWavelengthMicrometers ?? SurfaceFringePerturbation.DefaultTestWavelengthMicrometers)
                    : "-",
                operand.Kind switch
                {
                    ToleranceOperandKind.FringeZernikeIrregularity => $"Z{operand.MinimumZernikeTerm}–Z{operand.MaximumZernikeTerm}",
                    ToleranceOperandKind.StandardZernikeIrregularity => $"Z{operand.MinimumZernikeTerm}–Z{operand.MaximumZernikeTerm} RMS (mm)",
                    _ when operand.Kind.UsesIsoUnits() => FormatIsoMagnitude(operand),
                    _ => "-"
                },
                operand.FreezeSolve ? $"冻结求解 {operand.Comment}" : operand.Comment));
        }

        builder.AppendLine();
        var jointSurfaces = enabled.GroupBy(row => row.SurfaceNumber)
            .Where(group => group.Any(row => row.Kind == ToleranceOperandKind.IsoIrregularityPv)
                && group.Any(row => row.Kind == ToleranceOperandKind.IsoRotationalIrregularityPv))
            .Select(group => group.Key).ToArray();
        if (jointSurfaces.Length > 0)
        {
            builder.AppendLine($"ISOB + ISOC 联合标定表面：{string.Join(", ", jointSurfaces)}");
            builder.AppendLine();
        }
        builder.AppendLine("公差分析结果:");
        builder.AppendLine();
        if (_lastResult is null)
        {
            builder.AppendLine("尚未运行灵敏度或 Monte Carlo 公差分析。");
            return builder.ToString();
        }

        if (_lastResult.SourceRevision != document.Revision)
        {
            builder.AppendLine("之前的公差分析结果对应旧系统版本，已禁止写入当前系统报告。请重新运行公差分析。");
            return builder.ToString();
        }

        builder.AppendLine(_lastResult.Summary);
        builder.AppendLine(_lastResult.Details);
        AppendMtfReport(builder, _lastResult);
        builder.AppendLine();
        if (_lastResult.InverseRows is { Count: > 0 } inverseRows)
        {
            builder.AppendLine(_analysisMode == ToleranceAnalysisMode.InverseIncrement
                ? $"反向增量结果（目标评价值 {_lastResult.InverseTarget}）"
                : $"反向极限结果（目标评价值 {_lastResult.InverseTarget}）");
            builder.AppendLine(FixedColumns(
                "操作数",
                "原最小",
                "调整最小",
                "原最大",
                "调整最大",
                "负端状态",
                "正端状态"));
            foreach (var row in inverseRows)
            {
                builder.AppendLine(FixedColumns(
                    row.Perturbation,
                    row.Minimum.OriginalTolerance,
                    row.Minimum.AdjustedTolerance,
                    row.Maximum.OriginalTolerance,
                    row.Maximum.AdjustedTolerance,
                    InverseStatusText(row.Minimum.Status),
                    InverseStatusText(row.Maximum.Status)));
                AppendLimitingConfiguration(builder, "负端", row.Minimum);
                AppendLimitingConfiguration(builder, "正端", row.Maximum);
            }

            builder.AppendLine();
        }

        if (_lastResult.SensitivityStatistics is not null)
        {
            builder.AppendLine("灵敏度 RSS 预计性能");
            builder.AppendLine(FixedColumns(
                "名义值",
                "RSS 预计变化",
                "预计评价值"));
            builder.AppendLine(FixedColumns(
                _lastResult.SensitivityStatistics.Nominal,
                _lastResult.SensitivityStatistics.RssEstimatedChange,
                _lastResult.SensitivityStatistics.EstimatedCriterion));
            builder.AppendLine();
        }

        if (_lastResult.Statistics is not null)
        {
            builder.AppendLine("Monte Carlo 统计摘要");
            builder.AppendLine(FormatStatistics(_lastResult.Statistics));
            builder.AppendLine();
        }

        if (_lastResult.SensitivityRows.Count > 0)
        {
            builder.AppendLine("灵敏度（逐项施加最小/最大公差）");
            builder.AppendLine(FixedColumns("操作数", "负极限", "正极限", "最坏值", "变化"));
            var sensitivityRows = _worstSensitivityCount > 0
                ? _lastResult.SensitivityRows.Take(_worstSensitivityCount)
                : _lastResult.SensitivityRows;
            foreach (var row in sensitivityRows)
            {
                builder.AppendLine(FixedColumns(
                    row.Perturbation,
                    row.NegativeMerit,
                    row.PositiveMerit,
                    row.WorstMerit,
                    row.DeltaMerit));
                if (row.Polynomial is { } fit)
                {
                    builder.AppendLine($"  {fit.Terms} 项多项式拟合    {ToleranceResultsPanel.FitDescription(fit)}");
                    if (fit.Samples.Count > 0)
                    {
                        builder.AppendLine("    扰动 Δ    实算评价值    拟合评价值    残差（实算 − 拟合）");
                        foreach (var point in fit.Samples)
                            builder.AppendLine(FormattableString.Invariant(
                                $"    {point.Delta:G12}    {point.Criterion:G12}    {point.Fitted:G12}    {point.Criterion - point.Fitted:G8}"));
                    }
                }
                AppendFields(builder, "负极限", row.NegativeFields);
                AppendFields(builder, "正极限", row.PositiveFields);
                AppendCompensators(builder, "负极限", row.NegativeCompensators);
                AppendCompensators(builder, "正极限", row.PositiveCompensators);
                AppendConfigurations(builder, "负极限", row.NegativeConfigurations);
                AppendConfigurations(builder, "正极限", row.PositiveConfigurations);
                AppendStages(builder, row.NegativeStages, "负极限");
                AppendStages(builder, row.PositiveStages, "正极限");
            }

            builder.AppendLine();
        }
        else if (_analysisMode == ToleranceAnalysisMode.SkipSensitivity)
        {
            builder.AppendLine("灵敏度：已按运行设置跳过。");
            builder.AppendLine();
        }

        if (_showMonteCarloTrials && _lastResult.TrialRows.Count > 0)
        {
            builder.AppendLine("Monte Carlo（全部公差同时随机施加）");
            builder.AppendLine(FixedColumns("试验", "补偿前", "补偿后", "相对名义变化"));
            foreach (var row in _lastResult.TrialRows)
            {
                builder.AppendLine(FixedColumns(
                    row.Trial.ToString(),
                    row.Merit,
                    row.CompensatedMerit,
                    row.Degradation));
                if (!string.IsNullOrWhiteSpace(row.Error)) builder.AppendLine($"  失效原因　{row.Error}");
                if (row.Passed.HasValue) builder.AppendLine($"  验收：{(row.Passed.Value ? "合格" : "不合格")}");
                AppendFields(builder, "补偿前", row.UncompensatedFields);
                AppendFields(builder, "补偿后", row.Fields);
                AppendCompensators(builder, "试验", row.Compensators);
                AppendStages(builder, row.Stages);
                AppendConfigurations(builder, "补偿前", row.UncompensatedConfigurations);
                AppendConfigurations(builder, "补偿后", row.Configurations);
            }
        }

        return builder.ToString();
    }

    private static string InverseStatusText(ToleranceInverseEndpointStatus status) => status switch
    {
        ToleranceInverseEndpointStatus.UnchangedWithinTarget => "保留",
        ToleranceInverseEndpointStatus.Tightened => "已收紧",
        ToleranceInverseEndpointStatus.ZeroRange => "零范围",
        _ => "不支持"
    };

    private static string ToleranceLocation(ToleranceOperandDto operand) => operand.Kind switch
    {
        ToleranceOperandKind.TestWavelength or ToleranceOperandKind.Statistics => "-",
        ToleranceOperandKind.MechanicalPivot => $"MPVT {operand.ParameterIndex}",
        ToleranceOperandKind.RandomSeed => $"SEED {operand.ParameterIndex}",
        _ when operand.Kind.IsRoll() => $"{operand.SurfaceNumber}-{operand.EndSurfaceNumber} / {operand.ParameterIndex}",
        ToleranceOperandKind.Thickness when operand.EndSurfaceNumber >= 0 && operand.EndSurfaceNumber != operand.SurfaceNumber =>
            $"{operand.SurfaceNumber} → {operand.EndSurfaceNumber}",
        _ when operand.Kind.IsElementRange() =>
            $"{operand.SurfaceNumber}-{operand.EndSurfaceNumber}",
        _ when operand.Kind.CoatingParameter().HasValue => $"{operand.SurfaceNumber}:L{operand.ParameterIndex}",
        ToleranceOperandKind.AsphereCoefficient or ToleranceOperandKind.InverseParameter or ToleranceOperandKind.ParameterCompensator =>
            $"{operand.SurfaceNumber}:P{operand.ParameterIndex}",
        _ => operand.SurfaceNumber.ToString(CultureInfo.InvariantCulture)
    };

    internal ToleranceChartView BuildHistogramChartView() => ToleranceChartBuilder.Histogram(CurrentResult, ResultCriterion);

    internal ToleranceChartView BuildYieldChartView() => ToleranceChartBuilder.Yield(CurrentResult, ResultCriterion, _resultYieldLimit);

    private static ToleranceOperandDto? FindOperand(
        IReadOnlyList<ToleranceOperandDto> operands,
        ToleranceOperandKind kind,
        int surfaceNumber) =>
        operands.FirstOrDefault(operand => operand.Kind == kind && operand.SurfaceNumber == surfaceNumber);

    private static string FormatRadius(double radius) =>
        !double.IsFinite(radius) || Math.Abs(radius) < 1e-12
            ? NumericDisplayFormatter.Format(double.PositiveInfinity)
            : FormatNumber(radius);

    private static string FormatOperandMinimum(ToleranceOperandDto? operand) =>
        operand is null ? "-" : FormatNumber(operand.Minimum);

    private static string FormatOperandMaximum(ToleranceOperandDto? operand) =>
        operand is null ? "-" : FormatNumber(operand.Maximum);

    private static string FormatOperandRange(ToleranceOperandDto? operand) =>
        operand is null ? "-" : $"{FormatNumber(operand.Minimum)} / {FormatNumber(operand.Maximum)}";

    private static string FormatNumber(double value) =>
        double.IsFinite(value)
            ? value.ToString("0.#####", CultureInfo.InvariantCulture)
            : "-";

    private static string FixedColumns(params string[] values)
    {
        var widths = new[] { 8, 16, 16, 16, 16, 16, 16, 16, 16 };
        var builder = new StringBuilder();
        for (var index = 0; index < values.Length; index++)
        {
            var text = (values[index] ?? string.Empty)
                .ReplaceLineEndings(" ")
                .Trim();
            var width = widths[Math.Min(index, widths.Length - 1)];
            builder.Append(text.Length >= width ? text[..Math.Min(text.Length, width - 1)] + " " : text.PadRight(width));
        }

        return builder.ToString().TrimEnd();
    }

    private void Renumber()
    {
        for (var index = 0; index < _operands.Count; index++)
        {
            _operands[index].Index = index + 1;
        }

        _operandGrid.ItemsSource = null;
        _operandGrid.ItemsSource = _operands;
    }

    private static string FormatStatistics(TolerancingStatisticsDto? statistics)
    {
        if (statistics is null)
        {
            return "尚未运行公差分析。";
        }

        return $"名义评价：{statistics.Nominal}{Environment.NewLine}"
            + $"Monte Carlo 平均值：{statistics.Mean}{Environment.NewLine}"
            + $"标准差：{statistics.StandardDeviation}{Environment.NewLine}"
            + $"最小值 / 最大值：{statistics.Minimum} / {statistics.Maximum}{Environment.NewLine}"
            + $"P05：{statistics.Percentile05}    P50：{statistics.Percentile50}{Environment.NewLine}"
            + $"P90：{statistics.Percentile90}{Environment.NewLine}"
            + $"P95：{statistics.Percentile95}{Environment.NewLine}"
            + $"预计合格率：{statistics.Yield}";
    }

    private static string FormatIsoMagnitude(ToleranceOperandDto operand)
    {
        var measure = operand.Kind == ToleranceOperandKind.IsoIrregularityRms ? "RMS" : "P–V";
        var unit = operand.IsoUnit switch
        {
            IsoSurfaceFormUnit.Nanometers => "nm",
            IsoSurfaceFormUnit.Micrometers => "µm",
            _ => "fringes"
        };
        return $"{measure} ({unit})";
    }

    private static string KindName(ToleranceOperandKind kind) => kind switch
    {
        ToleranceOperandKind.Radius => "曲率半径",
        ToleranceOperandKind.Thickness => "厚度/间隔",
        ToleranceOperandKind.Conic => "圆锥系数",
        ToleranceOperandKind.DecenterX => "表面 X 偏心",
        ToleranceOperandKind.DecenterY => "表面 Y 偏心",
        ToleranceOperandKind.TiltX => "表面 X 倾斜",
        ToleranceOperandKind.TiltY => "表面 Y 倾斜",
        ToleranceOperandKind.ElementDecenterX => "元件 X 偏心",
        ToleranceOperandKind.ElementDecenterY => "元件 Y 偏心",
        ToleranceOperandKind.ElementTiltX => "元件 X 倾斜",
        ToleranceOperandKind.ElementTiltY => "元件 Y 倾斜",
        ToleranceOperandKind.Curvature => "曲率 (1/mm)",
        ToleranceOperandKind.ClearSemiDiameter => "通光半径 (mm)",
        ToleranceOperandKind.SurfaceRadialDecenter => "单面径向偏心 (mm)",
        ToleranceOperandKind.SurfaceRunoutX => "单面 X 跳动 (mm)",
        ToleranceOperandKind.SurfaceRunoutY => "单面 Y 跳动 (mm)",
        ToleranceOperandKind.ElementRadialDecenter => "镜组径向偏心 (mm)",
        ToleranceOperandKind.ElementTiltZ => "镜组 Z 旋转 (°)",
        ToleranceOperandKind.RollX => "绕曲率中心 X 向滚转 (°)",
        ToleranceOperandKind.RollY => "绕曲率中心 Y 向滚转 (°)",
        ToleranceOperandKind.RollRadial => "绕曲率中心径向滚转 (°)",
        ToleranceOperandKind.RollRunoutX => "滚转 X 跳动 (mm)",
        ToleranceOperandKind.RollRunoutY => "滚转 Y 跳动 (mm)",
        ToleranceOperandKind.RollRunoutRadial => "滚转径向跳动 (mm)",
        ToleranceOperandKind.BreakDecenterX => "坐标间断 X 偏心 (mm)",
        ToleranceOperandKind.BreakDecenterY => "坐标间断 Y 偏心 (mm)",
        ToleranceOperandKind.BreakTiltX => "坐标间断 X 倾斜 (°)",
        ToleranceOperandKind.BreakTiltY => "坐标间断 Y 倾斜 (°)",
        ToleranceOperandKind.BreakTiltZ => "坐标间断 Z 旋转 (°)",
        ToleranceOperandKind.MechanicalPivot => "机械支点 (参数 0–4)",
        ToleranceOperandKind.RandomSeed => "随机种子 (参数)",
        ToleranceOperandKind.AsphereCoefficient => "非球面参数",
        ToleranceOperandKind.ParameterCompensator => "参数补偿器",
        ToleranceOperandKind.CoatingMultiplier => "膜厚倍率",
        ToleranceOperandKind.CoatingIndexOffset => "膜层折射率偏移",
        ToleranceOperandKind.CoatingExtinctionOffset => "膜层消光系数偏移",
        ToleranceOperandKind.InverseParameter => "参数倒数",
        ToleranceOperandKind.RefractiveIndex => "折射率",
        ToleranceOperandKind.AbbeNumber => "阿贝数",
        ToleranceOperandKind.Compensator => "补偿器",
        ToleranceOperandKind.FringePower => "曲率条纹",
        ToleranceOperandKind.FringeIrregularity => "面形不规则度（球差 + 像散）",
        ToleranceOperandKind.FringeZernikeIrregularity => "Fringe Zernike 面形不规则度",
        ToleranceOperandKind.StandardZernikeIrregularity => "Standard Zernike 面形 RMS",
        ToleranceOperandKind.IsoPower => "ISO 面形峰谷光焦度",
        ToleranceOperandKind.IsoIrregularityPv => "ISO 总不规则度峰谷值",
        ToleranceOperandKind.IsoRotationalIrregularityPv => "ISO 旋转对称不规则度峰谷值",
        ToleranceOperandKind.IsoIrregularityRms => "ISO 总不规则度 RMS",
        ToleranceOperandKind.TestWavelength => "检测波长 (µm)",
        ToleranceOperandKind.Statistics => "统计分布 (STAT)",
        ToleranceOperandKind.Unmapped => "未映射（见备注）",
        _ => kind.ToString()
    };

    private static Button CommandButton(string icon, string text) => new()
    {
        Content = new LocalIconLabel(icon, text),
        MinWidth = 94,
        Margin = new Thickness(0, 0, 6, 0)
    };

    private static NumericUpDown Number(decimal value, decimal minimum, decimal maximum, decimal increment, double width) => new()
    {
        Value = value,
        Minimum = minimum,
        Maximum = maximum,
        Increment = increment,
        Width = width,
        ShowButtonSpinner = false
    };

    private static ComboBox Picker(int selectedIndex, params string[] values) => new()
    {
        ItemsSource = values,
        SelectedIndex = selectedIndex,
        MinWidth = 145
    };

    private static DataGrid CreateGrid()
    {
        var grid = new DataGrid
        {
            // Keep the empty area hit-testable for pasting after deleting every row.
            Background = Brushes.Transparent,
            AutoGenerateColumns = false,
            CanUserReorderColumns = true,
            CanUserResizeColumns = true,
            GridLinesVisibility = DataGridGridLinesVisibility.All,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            MinHeight = 180
        };
        grid.BindThemeResource(DataGrid.RowBackgroundProperty, ThemeResourceBindings.Surface);
        return grid;
    }

    private static DataGridLength Pixels(double value) =>
        new(value, DataGridLengthUnitType.Pixel);

    private static Binding TwoWay(string propertyName) => new(propertyName)
    {
        Mode = BindingMode.TwoWay
    };

    private static decimal ToDecimal(double value) =>
        (decimal)Math.Clamp(value, -1_000_000, 1_000_000);

    private static double DoubleValue(NumericUpDown input, double fallback) =>
        input.Value.HasValue ? decimal.ToDouble(input.Value.Value) : fallback;

    private static int IntValue(NumericUpDown input, int fallback) =>
        input.Value.HasValue ? decimal.ToInt32(input.Value.Value) : fallback;

}

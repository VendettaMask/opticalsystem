using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Manufacturing;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class ManufacturabilityPanel : UserControl, IDisposable
{
    private readonly IPrescriptionService _prescription;
    private readonly IWorkspaceEventStream _events;
    private ManufacturabilitySettings _settings = new();
    private readonly TextBlock _basis = new()
    {
        Text = "规则用于设计阶段筛查，最终结论应由加工和检验人员审核。",
        VerticalAlignment = VerticalAlignment.Center,
        TextWrapping = TextWrapping.Wrap
    };
    private readonly DataGrid _metricGrid;
    private readonly LensDfmView _dfm;
    private readonly TabControl _pages;
    private ManufacturabilityReport? _report;
    private bool _disposed;

    public ManufacturabilityPanel(
        IPrescriptionService prescription,
        IWorkspaceEventStream events)
    {
        _prescription = prescription;
        _events = events;
        _metricGrid = BuildMetricGrid();
        _dfm = new LensDfmView(prescription);
        _pages = new TabControl
        {
            Name = "ManufacturingPages",
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel { Margin = new Thickness(10, 2, 10, 0) }),
            Padding = new Thickness(0, 3, 0, 0),
            Items =
            {
                PageTab("单片分析", "optical-drawing", _dfm),
                PageTab("几何筛查", "manufacturability-review", BuildPage())
            },
            SelectedIndex = 0
        };
        _pages.BindThemeResource(BackgroundProperty, ThemeResourceBindings.SubtleSurface);
        _pages.SelectionChanged += (_, args) =>
        {
            if (args.Source == _pages && _pages.SelectedIndex == 1) Refresh();
        };
        Content = _pages;

        _events.Changed += OnWorkspaceChanged;
        UiLocalization.LanguageChanged += OnLanguageChanged;
        _dfm.Reassess();
    }

    private static TabItem PageTab(string header, string icon, Control content) => new()
    {
        Header = header,
        HeaderTemplate = new FuncDataTemplate<string>((text, _) =>
            new LocalIconLabel(icon, text ?? "") { Margin = new Thickness(0, 0, 0, 4) }),
        Content = content,
        FontSize = DisplayTypography.Body,
        FontWeight = FontWeight.Medium,
        Padding = new Thickness(12, 5, 12, 4),
        MinHeight = UiDensity.StandardControlHeight
    };

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _dfm.Dispose();
        _events.Changed -= OnWorkspaceChanged;
        UiLocalization.LanguageChanged -= OnLanguageChanged;
    }

    private static DataGrid BuildMetricGrid()
    {
        var grid = BaseGrid();
        grid.Columns.Add(Column("元件", nameof(ManufacturabilityGeometryMetric.ElementNumber), 64));
        grid.Columns.Add(Column("表面", nameof(ManufacturabilityGeometryMetric.Surfaces), 76));
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "项目",
            SortMemberPath = nameof(ManufacturabilityGeometryMetric.Item),
            MinWidth = 118,
            Width = new DataGridLength(1.1, DataGridLengthUnitType.Star),
            CellTemplate = new FuncDataTemplate<ManufacturabilityGeometryMetric>((metric, _) =>
            {
                var label = new TextBlock { Text = metric.Item, VerticalAlignment = VerticalAlignment.Center };
                if (metric.LimitHint is { Length: > 0 } hint)
                {
                    label.FontWeight = FontWeight.SemiBold;
                    label.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextWarning);
                    ToolTip.SetTip(label, hint);
                    Avalonia.Automation.AutomationProperties.SetHelpText(label, hint);
                }
                return label;
            })
        });
        grid.Columns.Add(Column("计算值", nameof(ManufacturabilityGeometryMetric.Value), 152, 1.7));
        grid.Columns.Add(Column("说明", nameof(ManufacturabilityGeometryMetric.Note), 136, 1.45));
        grid.Name = "ManufacturingMetrics";
        grid.Styles.Add(new Style(selector => selector.OfType<DataGridCell>().Descendant().OfType<TextBlock>())
        {
            Setters =
            {
                new Setter(TextBlock.TextWrappingProperty, TextWrapping.Wrap),
                new Setter(TextBlock.MarginProperty, new Thickness(8, 6))
            }
        });
        grid.Styles.Add(new Style(selector => selector.OfType<DataGridRow>())
        {
            Setters = { new Setter(MinHeightProperty, Math.Max(38, UiDensity.CompactTableRowHeight)) }
        });
        return grid;
    }

    private void OnWorkspaceChanged(object? sender, WorkspaceChangedEventArgs args)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (_disposed) return;
            _dfm.Reassess(reset: true);
            if (_pages.SelectedIndex == 1) Refresh();
        });
    }

    private void Refresh()
    {
        if (_disposed)
        {
            return;
        }

        ManufacturabilityReport report;
        try
        {
            report = OpticalManufacturingModel.Evaluate(_prescription.GetSurfaces(), _settings);
        }
        catch (Exception exception) when (exception is NotSupportedException or InvalidOperationException or ArgumentException)
        {
            _metricGrid.ItemsSource = null;
            _report = null;
            PresentFailure(exception.Message);
            return;
        }
        _report = report;
        PresentReport(report);
    }

    private static DataGrid BaseGrid() => new()
    {
        AutoGenerateColumns = false,
        IsReadOnly = true,
        GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
        HeadersVisibility = DataGridHeadersVisibility.Column,
        RowHeight = double.NaN,
        ColumnHeaderHeight = UiDensity.TableHeaderHeight,
        BorderThickness = new Thickness(0)
    };

    private static DataGridTextColumn Column(string header, string property, double minimum, double? weight = null) => new()
    {
        Header = header,
        Binding = new Binding(property),
        Width = weight.HasValue ? new DataGridLength(weight.Value, DataGridLengthUnitType.Star) : new DataGridLength(minimum),
        MinWidth = minimum
    };
}

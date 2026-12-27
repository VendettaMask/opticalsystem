using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.MicroOptics;
using static OpticalSystemDesign.App.Services.UiLocalization;
using static OpticalSystemDesign.MicroOptics.NanoSpectrumSolver;

namespace OpticalSystemDesign.App.Laboratories;

internal sealed partial class MicroOpticsWindow
{
    private Control _anglePage = null!;
    private readonly NanoAnglePlot _anglePlot = new() { Name = "nano-angle-map" };
    private readonly TextBlock _angleSummary = Caption("", 13, true);
    private readonly ComboBox _angleWavelength = new()
    {
        Name = "nano-angle-wavelength",
        ItemsSource = Enumerable.Range(FirstNm, NanoSpectrumSolver.Count).ToArray(),
        MinWidth = 84,
        Height = 28,
        MinHeight = 0,
        Padding = new Thickness(7, 0),
        VerticalContentAlignment = VerticalAlignment.Center
    };
    private readonly DataGrid _angleTable = new()
    {
        Name = "nano-angle-orders",
        IsReadOnly = true,
        AutoGenerateColumns = false,
        HeadersVisibility = DataGridHeadersVisibility.Column,
        CanUserSortColumns = false,
        RowHeight = UiDensity.DenseTableRowHeight,
        ColumnHeaderHeight = UiDensity.TableHeaderHeight,
        SelectionMode = DataGridSelectionMode.Single
    };

    private void BuildAnglePage()
    {
        AutomationProperties.SetName(_angleWavelength, Text("波长 (nm)"));
        AutomationProperties.SetName(_angleTable, Text("角度探测"));
        _angleSummary.Name = "nano-angle-summary";
        _angleWavelength.SelectionChanged += (_, _) => RefreshAngleReadout();
        _spectrum.SelectedWavelength = _expandedSpectrum.SelectedWavelength =
            nm => _angleWavelength.SelectedItem = _scene.Precision == null ? (object)(int)nm : nm;
        foreach (var (key, label, minWidth) in new[]
        {
            ("Order", "(m, n)", 62), ("Theta", "θ (°)", 68), ("Phi", "φ (°)", 68),
            ("T", "T (%)", 82), ("R", "R (%)", 82), ("Accepted", "接收", 70)
        })
            _angleTable.Columns.Add(new DataGridTextColumn
            {
                Header = Text(label),
                Binding = new Binding(key),
                MinWidth = minWidth,
                Width = new DataGridLength(1, DataGridLengthUnitType.Star)
            });
        _angleTable.SelectionChanged += (_, _) => _anglePlot.SelectOrder(_angleTable.SelectedIndex);
        var header = Pair(Pair(_angleWavelength, Caption("nm"), "Auto,Auto"), _angleSummary, "Auto,*");
        header.Margin = new(8, 3, 8, 3);
        header.ColumnSpacing = 16;
        var results = Pair(_anglePlot, _angleTable, "Auto,*");
        results.ColumnSpacing = 0;
        results.SizeChanged += (_, e) =>
        {
            _anglePlot.IsVisible = e.NewSize.Width >= 625 && e.NewSize.Height >= 104;
            _anglePlot.Width = Math.Clamp(Math.Min(e.NewSize.Width - 470, e.NewSize.Height + 24), 124, 300);
        };
        _anglePage = Rows("Auto,*", header, results);
    }

    private void UpdateAngleData(string status, bool keepWavelength)
    {
        _angleWavelength.IsEnabled = _spectrum.Data.Count != 0;
        if (!_angleWavelength.IsEnabled)
        {
            _angleWavelength.SelectedIndex = -1;
            _angleSummary.Text = Text(status);
            ToolTip.SetTip(_angleSummary, _angleSummary.Text);
            _angleTable.ItemsSource = null;
            _anglePlot.Show([], _scene);
            return;
        }
        var data = _spectrum.Data;
        double? previous = keepWavelength && _angleWavelength.SelectedItem is { } current ? Convert.ToDouble(current) : null;
        _angleWavelength.ItemsSource = _scene.Precision == null
            ? data.Select(s => (int)s.Wavelength).ToArray()
            : data.Select(s => s.Wavelength).ToArray();
        double chosen = previous ?? _scene.Wavelength;
        _angleWavelength.SelectedIndex = chosen >= data[0].Wavelength && chosen <= data[^1].Wavelength
            ? Enumerable.Range(0, data.Count).MinBy(i => Math.Abs(chosen - data[i].Wavelength))
            : data.Count == NanoSpectrumSolver.Count ? -1 : 0;
        RefreshAngleReadout();
    }

    private void RefreshAngleReadout()
    {
        int index = _angleWavelength.SelectedIndex;
        var data = _spectrum.Data;
        var sample = index >= 0 && index < data.Count ? data[index] : null;
        _spectrum.SetCursor(sample?.Wavelength);
        _expandedSpectrum.SetCursor(sample?.Wavelength);
        IReadOnlyList<NanoDiffractionOrder> orders = sample is { Resolved: true } ? sample.Orders : [];
        _angleSummary.Text = sample == null ? Text("请选择波长。") :
            !sample.Resolved ? NanoSpectrum.UnresolvedLabel(sample) :
            $"{Text("接收 T")}  {sample.DetectedTransmission:P3}      {Text("接收 R")}  {sample.DetectedReflection:P3}";
        if (sample?.Cutoff?.VerifiedStepNm is double step)
            _angleSummary.Text = string.Format(Text("FDFD 网格 {0} nm    {1}"), step.ToString("G4"), _angleSummary.Text);
        if (sample?.Cutoff?.VerifiedFourierOrder is int order)
            _angleSummary.Text = string.Format(Text("RCWA 阶数 ±{0}    {1}"), order, _angleSummary.Text);
        ToolTip.SetTip(_angleSummary, _angleSummary.Text);
        _anglePlot.Show(orders, _scene);
        _angleTable.ItemsSource = orders.Select(o => new
        {
            Order = $"({o.M}, {o.N})",
            Theta = o.Direction.PolarDegrees.ToString("0.####"),
            Phi = o.Direction.AzimuthDegrees?.ToString("0.####") ?? "—",
            T = (100 * o.Transmission).ToString("G6"),
            R = (100 * o.Reflection).ToString("G6"),
            Accepted = (o.InTransmissionCone, o.InReflectionCone) switch
            {
                (true, true) => "T · R",
                (true, false) => "T",
                (false, true) => "R",
                _ => "—"
            }
        }).ToArray();
    }
}

using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class AnalysisPanel
{
    internal static double AnalysisFooterTextSize => DisplayTypography.CompactBody;
    internal static double AnalysisFooterTitleSize => DisplayTypography.CardTitle;
    internal static double AnalysisFooterCaptionSize => DisplayTypography.Caption;
    internal const double AnalysisFooterHeight = PlotCaption.MinimumHeight;
    internal const double AnalysisPlotMinimumHeight = 280;

    internal void PresentResult(
        AnalysisViewDto view,
        OpticalDocumentSnapshot document,
        DateTimeOffset generatedAt,
        SceneDto? cardinalScene = null)
    {
        var presentationStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        var presentationContext = $"Analysis {AnalysisKey} instance={InstanceId:N} presentation";
        System.Diagnostics.Trace.TraceInformation($"{presentationContext} started. Kind={view.PresentationKind} Points={view.Series.Sum(series => series.Points.Count)} Rows={view.Table?.Rows.Count ?? view.Rows.Count}");
        if (view.Outcome == AnalysisOutcome.Success &&
            (view.PresentationKind == AnalysisPresentationKind.YYbar || AnalysisKey == "Angle vs Image Height"))
        {
            var source = string.IsNullOrWhiteSpace(document.Path) ? document.Name : document.Path;
            var date = generatedAt.LocalDateTime.ToString("yyyy/M/d", CultureInfo.InvariantCulture);
            var lineEnd = view.ReportText.IndexOf(Environment.NewLine, StringComparison.Ordinal);
            var identity = $"文件：{source}{Environment.NewLine}日期：{date}{Environment.NewLine}";
            view = view with
            {
                ReportText = view.ReportText.Insert(
                lineEnd < 0 ? 0 : lineEnd + Environment.NewLine.Length, identity)
            };
        }
        _view = view;
        _resultHost.Content = BuildResultContent(view, document, generatedAt, cardinalScene);
        if (_resultHost.Content is TabControl tabs)
        {
            tabs.SelectionChanged += (_, _) => UpdateImageExportButton();
        }
        UpdateImageExportButton();
        System.Diagnostics.Trace.TraceInformation($"{presentationContext} completed in {System.Diagnostics.Stopwatch.GetElapsedTime(presentationStarted).TotalMilliseconds:F0} ms.");
    }

    private static Control BuildResultContent(
        AnalysisViewDto view,
        OpticalDocumentSnapshot document,
        DateTimeOffset generatedAt,
        SceneDto? cardinalScene = null)
    {
        if (view.TelecentricitySummary is not null)
            view = view with
            {
                Series = view.Series.Select(series => series with
                {
                    Name = UiLocalization.Text(series.Name),
                    LegendLabel = UiLocalization.Text(series.LegendLabel)
                }).ToArray(),
                Table = view.Table is null ? null : view.Table with
                {
                    Rows = view.Table.Rows.Select(row => (IReadOnlyList<string>)row
                        .Select((value, index) => index == row.Count - 1 ? UiLocalization.Text(value) : value).ToArray()).ToArray()
                }
            };
        if (view.PresentationKind == AnalysisPresentationKind.TextReport)
            return BuildReportTextBox(view.ReportText);

        if (IsCardinalPointsView(view) && cardinalScene?.TwoDimensional is not null)
        {
            return new ResponsiveAnalysisPlotHost
            {
                Child = new UniformDiagramPage(
                BuildCardinalPointsScene(view, cardinalScene), BuildAnalysisTitleBlock(view, document, generatedAt))
            };
        }

        if (IsSeidelCoefficientsView(view))
        {
            return BuildSeidelCoefficientsReport(view, document, generatedAt);
        }

        if (IsZernikeFringeView(view)
            || IsZernikeStandardView(view)
            || IsZernikeAnnularView(view))
        {
            return BuildZernikeCoefficientReport(view, document, generatedAt);
        }

        var plotRoot = view.PlotPanes.Count > 0
            ? IsStandardSpotView(view)
                ? BuildStandardSpotPanePlot(view.PlotPanes)
                : view.Series.FirstOrDefault() is
                {
                    Kind: AnalysisSeriesKind.Raster, ColorMap: AnalysisColorMap.Gray,
                    ValueMaximum: not null
                } irradiance && irradiance.ValueLabel.StartsWith("W/", StringComparison.Ordinal)
                ? new WavefrontSurfaceControl
                {
                    Series = irradiance,
                    DisplayAs = "灰度",
                    ColorBarTitle = "辐照度",
                    ColorBarUnit = irradiance.ValueLabel,
                    XAxisLabel = irradiance.XAxisLabel,
                    YAxisLabel = irradiance.YAxisLabel,
                    ColorBarTickFormat = "0.0E+0",
                    ValueMinimum = 0,
                    ValueMaximum = irradiance.ValueMaximum
                }
                : IsThroughFocusSpotView(view)
                ? BuildThroughFocusSpotPanePlot(view.PlotPanes, view.PlotPaneColumns)
                : IsConfigurationMatrixSpotView(view)
                ? BuildConfigurationMatrixSpotPanePlot(view.PlotPanes, view.PlotPaneColumns)
                : IsMatrixSpotView(view)
                ? BuildMatrixSpotPanePlot(view.PlotPanes, view.PlotPaneColumns)
                : IsRayFanView(view) || IsPupilAberrationView(view) || IsOpticalPathDifferenceView(view)
                ? BuildPairedFanPanePlot(
                    view.PlotPanes,
                    defaultSquareCells: IsRayFanView(view) || IsPupilAberrationView(view))
                : view.PresentationKind == AnalysisPresentationKind.ContrastLossMap && view.PlotPanes.Count >= 2
                    ? BuildContrastLossPlot(view)
                    : BuildPanePlot(view.PlotPanes, view.PlotPaneColumns,
                        alignTitleRows: view.PresentationKind == AnalysisPresentationKind.FieldCurvatureAndDistortion)
            : IsSeidelDiagramView(view)
                ? BuildSeidelDiagramPlot(view)
                : view.PresentationKind == AnalysisPresentationKind.Interferogram
                    ? BuildInterferogramPlot(view)
                : IsWavefrontMapView(view)
                    ? BuildWavefrontMapPlot(view)
                : view.PresentationKind == AnalysisPresentationKind.MtfGrid
                    ? BuildMtfGridPlot(view)
                : IsFftPsfView(view)
                    ? BuildFftPsfPlot(view)
                : IsHuygensPsfView(view)
                    ? BuildHuygensPsfPlot(view)
                : IsFoucaultView(view)
                    ? BuildFoucaultPlot(view)
                : IsFullFieldAberrationView(view)
                    ? BuildFullFieldAberrationPlot(view)
                : view.PresentationKind == AnalysisPresentationKind.PolarizationPupil
                    ? BuildPolarizationPupilPlot(view)
                : view.PresentationKind == AnalysisPresentationKind.SurfaceMap
                    ? BuildSurfaceDataPlot(view)
                : BuildSinglePlot(view);
        var titleBlock = BuildAnalysisTitleBlock(view, document, generatedAt);
        var plotPage = new UniformDiagramPage(plotRoot, titleBlock,
            preservePlotGeometry: !IsStandardSpotView(view)
                && (view.PlotOptions.EqualAspect || view.PlotPanes.Any(pane => pane.PlotOptions.EqualAspect)),
            fitPlotToSheet: IsConfigurationMatrixSpotView(view) || IsMatrixSpotView(view));
        AnalysisArtwork.SetKind(plotPage, AnalysisArtwork.For(view));
        Control resultsGrid = BuildResultsGrid(view);
        if (view.PresentationKind == AnalysisPresentationKind.NonSequentialPst && view.ReportSections is { Count: > 0 } sections)
        {
            resultsGrid = new TabControl
            {
                ItemsSource = sections.Select(section => AnalysisResultTab(UiLocalization.Text(section.Label),
                    BuildResultsGrid(view with
                    {
                        Table = section.Table with
                        {
                            Columns = section.Table.Columns.Select(UiLocalization.Text).ToArray(),
                            Rows = section.Table.Rows.Select(row => (IReadOnlyList<string>)row.Select(value =>
                                double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                                    ? NumericDisplayFormatter.Format(number) : UiLocalization.Text(value)).ToArray()).ToArray()
                        }
                    }))).ToArray()
            };
        }
        var resultTabs = new AnalysisResultTabs
        {
            TabStripPlacement = Avalonia.Controls.Dock.Bottom,
            ItemsSource = new object[]
            {
                AnalysisResultTab("绘图", new ResponsiveAnalysisPlotHost { Child = plotPage }),
                AnalysisResultTab("数据", resultsGrid),
                AnalysisResultTab("文本", BuildReportTextBox(view.ReportText))
            },
            SelectedIndex = DefaultResultTab(view)
        };
        resultTabs.BindThemeResource(TabControl.BackgroundProperty, ThemeResourceBindings.PlotBackground);
        return resultTabs;
    }

    private static TextBox BuildReportTextBox(string text)
    {
        var report = new TextBox
        {
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            Classes = { ProductFonts.NumericClass },
            Text = text
        };
        UiLocalization.BindLanguage(report, () => report.Text = UiLocalization.AnalysisReport(text));
        report.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        report.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        return report;
    }

    private static int DefaultResultTab(AnalysisViewDto view)
    {
        if (view.PresentationKind == AnalysisPresentationKind.SurfaceSagTable) return 1;
        // Select actual result content without using localized analysis names.
        var series = view.PlotPanes.Count > 0
            ? view.PlotPanes.SelectMany(pane => pane.Series)
            : view.Series;
        if (series.Any(item => item.Points.Count > 0)) return 0;
        if ((view.Table?.Rows.Count ?? view.Rows.Count) > 0) return 1;
        return string.IsNullOrWhiteSpace(view.ReportText) ? 0 : 2;
    }

    internal static TabItem AnalysisResultTab(string header, Control content)
    {
        return new AnalysisResultTab
        {
            Header = header,
            Content = content,
            FontSize = AnalysisFooterTextSize,
            FontWeight = FontWeight.Medium,
            MinHeight = 30,
            Padding = new Thickness(12, 4)
        };
    }

    private static bool IsCardinalPointsView(AnalysisViewDto view)
    {
        return view.PresentationKind == AnalysisPresentationKind.CardinalPoints;
    }

    private static bool IsSeidelCoefficientsView(AnalysisViewDto view)
    {
        return view.PresentationKind == AnalysisPresentationKind.SeidelCoefficients;
    }

    private static bool IsZernikeFringeView(AnalysisViewDto view)
    {
        return view.PresentationKind == AnalysisPresentationKind.ZernikeFringe;
    }

    private static bool IsZernikeStandardView(AnalysisViewDto view)
    {
        return view.PresentationKind == AnalysisPresentationKind.ZernikeStandard;
    }

    private static bool IsZernikeAnnularView(AnalysisViewDto view)
    {
        return view.PresentationKind == AnalysisPresentationKind.ZernikeAnnular;
    }

    private static bool IsSeidelDiagramView(AnalysisViewDto view)
    {
        return view.PresentationKind == AnalysisPresentationKind.SeidelDiagram;
    }

    private static bool IsFullFieldAberrationView(AnalysisViewDto view)
    {
        return view.PresentationKind == AnalysisPresentationKind.FullFieldAberration;
    }

    private static bool IsWavefrontMapView(AnalysisViewDto view)
    {
        return view.PresentationKind == AnalysisPresentationKind.WavefrontMap;
    }

    private static Control BuildWavefrontMapPlot(AnalysisViewDto view)
    {
        return new WavefrontSurfaceControl
        {
            Series = view.Series.FirstOrDefault(),
            RotationDegrees = FindRowNumber(view, "旋转", 0),
            DisplayScale = FindRowNumber(view, "显示缩放", 1),
            SpatialDisplayScaleX = view.PlotOptions.SpatialDisplayScaleX,
            SpatialDisplayScaleY = view.PlotOptions.SpatialDisplayScaleY,
            SpatialGeometry = view.PlotOptions.SpatialGeometry,
            DisplayAs = FindRowText(view, "显示为", "表面"),
            MinHeight = DisplayTypography.Scale(AnalysisPlotMinimumHeight),
            MinWidth = DisplayTypography.Scale(360)
        };
    }

    private static Control BuildMtfGridPlot(AnalysisViewDto view)
    {
        var series = view.Series.FirstOrDefault();
        var range = (series?.ValueMaximum ?? 1) - (series?.ValueMinimum ?? 0);
        var digits = Math.Clamp((int)Math.Ceiling(-Math.Log10(Math.Max(1e-10, range) / 8)) + 1, 3, 10);
        var plot = new WavefrontSurfaceControl
        {
            Series = series,
            RotationDegrees = FindRowNumber(view, "旋转", 0),
            DisplayScale = FindRowNumber(view, "显示缩放", 1),
            DisplayAs = FindRowText(view, "显示为", "伪彩色"),
            XAxisLabel = series?.XAxisLabel ?? "",
            YAxisLabel = series?.YAxisLabel ?? "",
            ZAxisLabel = series?.ValueLabel,
            ColorBarTitle = series?.ValueLabel ?? "MTF",
            ColorBarUnit = "",
            ValueMinimum = series?.ValueMinimum,
            ValueMaximum = series?.ValueMaximum,
            ColorBarTickFormat = "0." + new string('#', digits),
            SpatialDisplayScaleX = view.PlotOptions.SpatialDisplayScaleX,
            SpatialDisplayScaleY = view.PlotOptions.SpatialDisplayScaleY,
            MinHeight = DisplayTypography.Scale(AnalysisPlotMinimumHeight),
            MinWidth = DisplayTypography.Scale(360)
        };
        AutomationProperties.SetName(plot, view.Name);
        return plot;
    }

    private static Control BuildInterferogramPlot(AnalysisViewDto view) => new WavefrontSurfaceControl
    {
        Series = view.Series.FirstOrDefault(),
        DisplayAs = view.InterferogramSummary?.ShowAs ?? "灰度",
        ColorMapOverride = view.Series.FirstOrDefault()?.ColorMap ?? AnalysisColorMap.InverseGray,
        ContourLevels = view.InterferogramSummary?.ContourLevels,
        SpatialDisplayScaleX = view.PlotOptions.SpatialDisplayScaleX,
        SpatialDisplayScaleY = view.PlotOptions.SpatialDisplayScaleY,
        ColorBarTitle = "条纹强度",
        ColorBarUnit = "归一化",
        ValueMinimum = 0,
        ValueMaximum = 1,
        MinHeight = DisplayTypography.Scale(AnalysisPlotMinimumHeight),
        MinWidth = DisplayTypography.Scale(360)
    };

    private static bool IsFftPsfView(AnalysisViewDto view)
    {
        return view.PresentationKind == AnalysisPresentationKind.FftPsf;
    }

    private static Control BuildFftPsfPlot(AnalysisViewDto view)
    {
        var logarithmic = FindRowText(view, "类型", "线性")
            .Contains("对数", StringComparison.Ordinal);
        return new WavefrontSurfaceControl
        {
            Series = view.Series.FirstOrDefault(),
            RotationDegrees = FindRowNumber(view, "旋转", 0),
            DisplayScale = 1,
            DisplayAs = FindRowText(view, "显示为", "伪彩色"),
            ColorBarTitle = view.PlotOptions.Title,
            ColorBarUnit = logarithmic ? "dB" : string.Empty,
            XAxisLabel = view.Series.FirstOrDefault()?.XAxisLabel ?? string.Empty,
            YAxisLabel = view.Series.FirstOrDefault()?.YAxisLabel ?? string.Empty,
            ValueMinimum = logarithmic ? null : 0,
            MinHeight = DisplayTypography.Scale(AnalysisPlotMinimumHeight),
            MinWidth = DisplayTypography.Scale(360)
        };
    }

    private static bool IsHuygensPsfView(AnalysisViewDto view)
    {
        return view.PresentationKind == AnalysisPresentationKind.HuygensPsf;
    }

    private static Control BuildHuygensPsfPlot(AnalysisViewDto view)
    {
        var logarithmic = FindRowText(view, "类型", "线性")
            .Contains("对数", StringComparison.Ordinal);
        return new WavefrontSurfaceControl
        {
            Series = view.Series.FirstOrDefault(),
            RotationDegrees = FindRowNumber(view, "旋转", 0),
            DisplayScale = 1,
            DisplayAs = FindRowText(view, "显示为", "伪彩色"),
            ColorBarTitle = view.PlotOptions.Title,
            ColorBarUnit = logarithmic ? "dB" : string.Empty,
            XAxisLabel = view.Series.FirstOrDefault()?.XAxisLabel ?? string.Empty,
            YAxisLabel = view.Series.FirstOrDefault()?.YAxisLabel ?? string.Empty,
            ValueMinimum = logarithmic ? null : 0,
            MinHeight = DisplayTypography.Scale(AnalysisPlotMinimumHeight),
            MinWidth = DisplayTypography.Scale(360)
        };
    }

    private static bool IsFoucaultView(AnalysisViewDto view)
    {
        return view.PresentationKind == AnalysisPresentationKind.Foucault;
    }

    private static Control BuildFoucaultPlot(AnalysisViewDto view)
    {
        return new FoucaultPlotControl
        {
            Series = view.Series.FirstOrDefault(),
            DisplayAs = FindRowText(view, "显示为", "灰度"),
            Logarithmic = view.PlotOptions.LogarithmicIntensity,
            MinHeight = DisplayTypography.Scale(AnalysisPlotMinimumHeight),
            MinWidth = DisplayTypography.Scale(360)
        };
    }

    private static Control BuildFullFieldAberrationPlot(AnalysisViewDto view)
    {
        if (view.Series.FirstOrDefault()?.Kind == AnalysisSeriesKind.Heatmap)
        {
            return new AnalysisPlotControl
            {
                Series = view.Series,
                SampledHeatmap = true,
                PlotOptions = view.PlotOptions with { ShowLegend = false, GridOpacity = 0, HideTopAndRightAxes = false },
                MinHeight = DisplayTypography.Scale(AnalysisPlotMinimumHeight),
                MinWidth = DisplayTypography.Scale(360)
            };
        }
        return new FullFieldAberrationControl
        {
            Series = view.Series.FirstOrDefault(),
            XFieldWidth = FindRowNumber(view, "X 视场宽度", 1),
            YFieldWidth = FindRowNumber(view, "Y 视场宽度", 1),
            FieldCenterX = FindRowNumber(view, "视场中心 X", 0),
            FieldCenterY = FindRowNumber(view, "视场中心 Y", 0),
            DisplayAs = FindRowText(view, "显示为", "图标"),
            DisplayMode = FindRowText(view, "显示", "绝对值"),
            MinHeight = DisplayTypography.Scale(AnalysisPlotMinimumHeight),
            MinWidth = DisplayTypography.Scale(360)
        };
    }

    private static string FindRowText(AnalysisViewDto view, string metric, string fallback)
    {
        return view.Rows.FirstOrDefault(row =>
                string.Equals(row.Metric, metric, StringComparison.Ordinal))?.Value
            ?? view.Rows.FirstOrDefault(row =>
                row.Metric.Contains(metric, StringComparison.Ordinal))?.Value
            ?? fallback;
    }

    private static Control BuildSeidelDiagramPlot(AnalysisViewDto view)
    {
        return new SeidelDiagramControl
        {
            Table = view.Table,
            Series = view.Series,
            MaximumAberration = view.PlotOptions.YMaximum is { } maximum && double.IsFinite(maximum) && maximum > 0
                ? maximum
                : FindRowNumber(view, "最大像差范围", 0.1),
            GridInterval = FindRowNumber(view, "网格线间隔", 0.01),
            MinHeight = DisplayTypography.Scale(AnalysisPlotMinimumHeight),
            MinWidth = DisplayTypography.Scale(360)
        };
    }

    private static double FindRowNumber(AnalysisViewDto view, string metric, double fallback)
    {
        var text = view.Rows.FirstOrDefault(row =>
            row.Metric.Contains(metric, StringComparison.Ordinal))?.Value;
        return TryNumber(text, out var value) ? value : fallback;
    }

    private static Control BuildSeidelCoefficientsReport(
        AnalysisViewDto view,
        OpticalDocumentSnapshot document,
        DateTimeOffset generatedAt)
    {
        var file = string.IsNullOrWhiteSpace(document.Path) ? document.Name : document.Path;
        var text = string.Join(Environment.NewLine, new[]
        {
            "像差系数数据表",
            "",
            $"文件：{file}",
            "题目：",
            $"日期：{generatedAt.LocalDateTime:yyyy/M/d}",
            "",
            view.ReportText
        });
        var report = BuildReportTextBox(text);
        report.FontSize = DisplayTypography.Body;
        report.Padding = new Thickness(14, 12);
        report.BindThemeResource(TextBox.FontFamilyProperty, ProductFonts.NumericResource);
        return view.ReportSections is { Count: > 0 } sections
            ? BuildSeidelReportSections(view, sections, file, generatedAt, report) : report;
    }

    private static Control BuildZernikeCoefficientReport(
        AnalysisViewDto view,
        OpticalDocumentSnapshot document,
        DateTimeOffset generatedAt)
    {
        var file = string.IsNullOrWhiteSpace(document.Path) ? document.Name : document.Path;
        var title = IsZernikeStandardView(view)
            ? "Zernike Standard系数数据表"
            : IsZernikeAnnularView(view)
                ? "Zernike Annular系数数据表"
                : "Zernike Fringe系数数据表";
        var text = string.Join(Environment.NewLine, new[]
        {
            title,
            "",
            $"文件：{file}",
            "题目：",
            $"日期：{generatedAt.LocalDateTime:yyyy/M/d}",
            "",
            view.ReportText
        });
        var report = BuildReportTextBox(text);
        report.FontSize = DisplayTypography.Body;
        report.Padding = new Thickness(14, 12);
        return report;
    }

    private static Control BuildCardinalPointsScene(AnalysisViewDto view, SceneDto scene)
    {
        var twoDimensional = scene.TwoDimensional!;
        var startSurface = twoDimensional.Surfaces
            .Where(surface => surface.SurfaceNumber > 0)
            .MinBy(surface => surface.SurfaceNumber)
            ?? twoDimensional.Surfaces.First();
        var endSurface = twoDimensional.Surfaces.MaxBy(surface => surface.SurfaceNumber)
            ?? twoDimensional.Surfaces[^1];
        var startZ = startSurface.Points.Select(point => point.Z).DefaultIfEmpty(twoDimensional.ZMin).Average();
        var endZ = endSurface.Points.Select(point => point.Z).DefaultIfEmpty(twoDimensional.ZMax).Average();
        var referenceSurfaceNumber = view.Rows
            .Where(row => string.Equals(row.Metric, "参考面", StringComparison.Ordinal))
            .Select(row => TryNumber(row.Value, out var number) ? (int?)Math.Round(number) : null)
            .FirstOrDefault()
            ?? endSurface.SurfaceNumber;
        var referenceSurface = twoDimensional.Surfaces.FirstOrDefault(surface =>
                surface.SurfaceNumber == referenceSurfaceNumber)
            ?? endSurface;
        var referenceZ = referenceSurface.Points
            .Select(point => point.Z)
            .DefaultIfEmpty(endZ)
            .Average();
        var annotations = new List<OpticSceneAnnotation2D>();
        annotations.Add(new OpticSceneAnnotation2D(
            referenceZ,
            $"参考面 S{referenceSurface.SurfaceNumber}  0.000000 mm",
            AnalysisSemanticColors.ReferencePlane,
            OpticSceneAnnotationPlacement2D.Above));

        AddPair("焦平面", "F物", "F像", AnalysisSemanticColors.FocalPlane);
        AddPair("主平面", "H物", "H像", AnalysisSemanticColors.PrincipalPlane);
        AddPair("反主平面", "H̄物", "H̄像", AnalysisSemanticColors.AntiPrincipalPlane);
        AddPair("节平面", "N物", "N像", AnalysisSemanticColors.NodalPlane);
        AddPair("反节平面", "N̄物", "N̄像", AnalysisSemanticColors.AntiNodalPlane);

        var sceneControl = new OpticSceneControl
        {
            Scene = scene,
            ViewMode = OpticSceneViewMode.TwoDimensional,
            VisualStyle = OpticSceneVisualStyle.OpticalLayout,
            ShowRays = true,
            ShowRayArrows = false,
            ShowScaleBar = true,
            MinHeight = DisplayTypography.Scale(AnalysisPlotMinimumHeight),
            MinWidth = DisplayTypography.Scale(360),
            Annotations2D = annotations
        };
        var table = BuildCardinalPointsTable(view, referenceSurface.SurfaceNumber);
        var content = new Grid
        {
            RowDefinitions = new RowDefinitions("3*,Auto"),
            Children = { sceneControl, table }
        };
        content.BindThemeResource(Panel.BackgroundProperty, ThemeResourceBindings.PlotBackground);
        Grid.SetRow(table, 1);
        if (view.ConfigurationScope is not null)
        {
            content.RowDefinitions.Insert(0, new RowDefinition(GridLength.Auto));
            Grid.SetRow(sceneControl, 1);
            Grid.SetRow(table, 2);
            content.Children.Add(new TextBlock { Text = ConfigurationCaption(view).Trim(), Margin = new Thickness(16, 6), TextWrapping = TextWrapping.Wrap });
        }
        return content;

        void AddPair(string rowName, string objectLabel, string imageLabel, Color color)
        {
            var row = view.Table?.Rows.FirstOrDefault(candidate =>
                string.Equals(candidate.ElementAtOrDefault(0), rowName, StringComparison.Ordinal));
            if (row is null
                || !TryNumber(row.ElementAtOrDefault(1), out var objectPosition)
                || !TryNumber(row.ElementAtOrDefault(2), out var imagePosition))
            {
                return;
            }

            var objectZ = startZ + objectPosition;
            var imageZ = endZ + imagePosition;
            annotations.Add(new OpticSceneAnnotation2D(
                objectZ,
                $"{objectLabel}  {FormatReferenceDistance(objectZ - referenceZ)} mm",
                color,
                OpticSceneAnnotationPlacement2D.Above));
            annotations.Add(new OpticSceneAnnotation2D(
                imageZ,
                $"{imageLabel}  {FormatReferenceDistance(imageZ - referenceZ)} mm",
                color,
                OpticSceneAnnotationPlacement2D.Below));
        }
    }

    private static string FormatReferenceDistance(double distance)
    {
        return distance.ToString("+0.000000;-0.000000;0.000000", CultureInfo.InvariantCulture);
    }

    private static Control BuildCardinalPointsTable(AnalysisViewDto view, int referenceSurfaceNumber)
    {
        if (view.Table is null)
        {
            return new Border();
        }

        var grid = new Grid
        {
            MinWidth = DisplayTypography.Scale(460),
            ColumnDefinitions = new ColumnDefinitions("1.4*,*,*"),
            RowDefinitions = new RowDefinitions(
                string.Join(',', Enumerable.Repeat("Auto", view.Table.Rows.Count + 1)))
        };
        foreach (var row in grid.RowDefinitions) row.MinHeight = DisplayTypography.Scale(28);
        for (var column = 0; column < view.Table.Columns.Count; column++)
        {
            AddCell(view.Table.Columns[column], 0, column, true);
        }

        for (var row = 0; row < view.Table.Rows.Count; row++)
        {
            for (var column = 0; column < view.Table.Columns.Count; column++)
            {
                AddCell(view.Table.Rows[row].ElementAtOrDefault(column) ?? string.Empty, row + 1, column, false);
            }
        }

        var panel = new StackPanel
        {
            Spacing = 4,
            Margin = new Thickness(24, 8, 24, 14),
            Children =
            {
                new TextBlock
                {
                    Text = $"基面数据（mm）    图中标注距离相对于参考面 S{referenceSurfaceNumber}",
                    FontSize = DisplayTypography.Body,
                    FontWeight = FontWeight.SemiBold,
                    TextWrapping = TextWrapping.Wrap
                },
                grid
            }
        };
        var border = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Child = panel
        };
        border.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return border;

        void AddCell(string text, int row, int column, bool header)
        {
            var cell = new TextBlock
            {
                Text = text,
                FontSize = header ? DisplayTypography.BodySmall : DisplayTypography.CompactBody,
                FontWeight = header ? FontWeight.SemiBold : FontWeight.Normal,
                TextWrapping = TextWrapping.Wrap,
                Classes = { column == 0 ? "interface-text" : ProductFonts.NumericClass },
                Margin = new Thickness(8, 3),
                HorizontalAlignment = column == 0 ? HorizontalAlignment.Left : HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetRow(cell, row);
            Grid.SetColumn(cell, column);
            grid.Children.Add(cell);
        }
    }

    private static bool TryNumber(string? text, out double value)
    {
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)
            || double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out value);
    }

    // Collection expressions can implement the indexer explicitly. Read the
    // table contract directly so display and clipboard work for every row type.
    private static Binding TableCellBinding(int column) => new()
    {
        Mode = BindingMode.OneWay,
        Converter = new FuncValueConverter<IReadOnlyList<string>?, string>(row =>
            row is not null && column < row.Count ? row[column] : string.Empty)
    };

    private static DataGrid BuildResultsGrid(AnalysisViewDto view)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false,
            CanUserReorderColumns = true,
            CanUserResizeColumns = true,
            GridLinesVisibility = DataGridGridLinesVisibility.All,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            ItemsSource = view.Table is null
                ? (System.Collections.IEnumerable)view.Rows
                : view.Table.Rows
        };
        grid.BindThemeResource(DataGrid.RowBackgroundProperty, ThemeResourceBindings.Surface);
        if (view.Table is not null)
        {
            var rowGroups = new Dictionary<IReadOnlyList<string>, string>(
                ReferenceEqualityComparer.Instance);
            for (var index = 0; index < view.Table.Rows.Count; index++)
            {
                rowGroups[view.Table.Rows[index]] = view.Table.RowGroups is not null
                    && index < view.Table.RowGroups.Count
                        ? view.Table.RowGroups[index]
                        : string.Empty;
            }
            grid.LoadingRow += (_, args) =>
            {
                if (args.Row.DataContext is not IReadOnlyList<string> row
                    || !rowGroups.TryGetValue(row, out var group))
                {
                    return;
                }

                if (group.Equals("实光线", StringComparison.Ordinal))
                {
                    args.Row.BindThemeResource(
                        DataGridRow.BackgroundProperty,
                        ThemeResourceBindings.AnalysisRealRayRowBackground);
                    args.Row.BindThemeResource(
                        DataGridRow.ForegroundProperty,
                        ThemeResourceBindings.AnalysisRealRayRowForeground);
                }
                else if (group.Equals("近轴光线", StringComparison.Ordinal))
                {
                    args.Row.BindThemeResource(
                        DataGridRow.BackgroundProperty,
                        ThemeResourceBindings.AnalysisParaxialRayRowBackground);
                    args.Row.BindThemeResource(
                        DataGridRow.ForegroundProperty,
                        ThemeResourceBindings.AnalysisParaxialRayRowForeground);
                }
            };
            for (var index = 0; index < view.Table.Columns.Count; index++)
            {
                grid.Columns.Add(new DataGridTextColumn
                {
                    Header = view.Table.Columns[index],
                    Binding = TableCellBinding(index),
                    Width = DataGridLength.Auto
                });
            }

            return grid;
        }

        grid.Columns.Add(new DataGridTextColumn
        {
            Header = "指标",
            Binding = UiLocalization.TranslateBinding(new Binding(nameof(AnalysisRowDto.Metric)), analysisMetric: true),
            Width = new DataGridLength(180)
        });
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = "值",
            Binding = view.Outcome == AnalysisOutcome.Success
                ? new Binding(nameof(AnalysisRowDto.Value))
                : UiLocalization.TranslateBinding(new Binding(nameof(AnalysisRowDto.Value))),
            Width = new DataGridLength(1, DataGridLengthUnitType.Star)
        });
        return grid;
    }

    private static Control BuildAnalysisErrorContent(string message)
    {
        var detail = new TextBlock
        {
            Text = message,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center
        };
        detail.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.MutedText);
        var panel = new StackPanel
        {
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 720,
            Children =
            {
                new LocalIcon
                {
                    IconName = "analysis-warning",
                    Width = 32,
                    Height = 32,
                    HorizontalAlignment = HorizontalAlignment.Center
                },
                new TextBlock
                {
                    Text = "分析未完成",
                    FontSize = DisplayTypography.EmptyStateTitle,
                    FontWeight = FontWeight.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center
                },
                detail
            }
        };
        return new Border
        {
            Padding = new Thickness(24),
            Child = panel
        };
    }

    private static Control BuildAnalysisTitleBlock(
        AnalysisViewDto view,
        OpticalDocumentSnapshot document,
        DateTimeOffset generatedAt)
    {
        if (IsPupilAberrationView(view) && view.ConfigurationScope is null)
        {
            return BuildPupilAberrationTitleBlock(view, generatedAt);
        }

        var overlay = view.ConfigurationScope?.Display == AnalysisConfigurationDisplay.Overlay;
        var compactSummary = overlay ? null : BuildCompactAnalysisSummary(view);
        var useFanFooter = !overlay && (IsRayFanView(view) || IsOpticalPathDifferenceView(view));
        var showPaneMetrics = !overlay && !IsConfigurationMatrixSpotView(view) && !IsStandardSpotView(view);
        var hasPaneMetrics = showPaneMetrics
            && view.PlotPanes.Any(pane => pane.Metrics is { Count: > 0 });
        var visibleRows = hasPaneMetrics || compactSummary is not null
            ? Array.Empty<AnalysisRowDto>()
            : view.Rows
                .Where(row => !string.IsNullOrWhiteSpace(row.Metric))
                .Take(4)
                .ToArray();
        var resultLines = overlay ? view.PresentationKind == AnalysisPresentationKind.YYbar
            ? "各结构独立计算，按图例叠加显示。"
            : "各结构独立计算，按图例叠加显示。\n各结构指标见“数据”页；完整结果见“文本”页。"
            : compactSummary?.Lines ?? (visibleRows.Length == 0
            ? "暂无摘要数据"
            : string.Join(Environment.NewLine, visibleRows.Select(row => $"{row.Metric}: {row.Value}")));
        if (!overlay && compactSummary is null && view.Rows.Count > visibleRows.Length)
        {
            resultLines += $"{Environment.NewLine}其余 {view.Rows.Count - visibleRows.Length} 项见“数据”页";
        }

        var left = new StackPanel
        {
            Spacing = 2,
            Margin = new Thickness(16, 8)
        };
        var analysisTitle = new TextBlock
        {
            Text = compactSummary?.Title ?? view.Name,
            FontSize = AnalysisFooterTitleSize,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };
        analysisTitle.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextPrimary);
        left.Children.Add(analysisTitle);
        var generatedAtText = new TextBlock
        {
            Text = generatedAt.LocalDateTime.ToString(compactSummary is null && !useFanFooter
                ? "yyyy/MM/dd HH:mm:ss"
                : "yyyy/M/d"),
            FontSize = AnalysisFooterCaptionSize
        };
        generatedAtText.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
        if (view.ConfigurationScope is null) left.Children.Add(generatedAtText);
        else left.Children.Add(new WrapPanel
        {
            Children = { generatedAtText, new TextBlock { Text = ConfigurationCaption(view), FontSize = AnalysisFooterCaptionSize, Margin = new Thickness(12, 0, 0, 0), TextWrapping = TextWrapping.Wrap } }
        });
        var resultSummary = new TextBlock
        {
            Text = resultLines,
            FontSize = AnalysisFooterTextSize,
            TextWrapping = TextWrapping.Wrap
        };
        resultSummary.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextSecondary);
        if (view.PresentationKind == AnalysisPresentationKind.Interferogram)
        {
            ToolTip.SetTip(resultSummary, "条纹由两光束 OPD 差生成；等强度、出瞳完全重叠。X/Y 倾斜为全瞳直径上的附加条纹数，倍率先于倾斜应用。");
        }
        var paneMetrics = showPaneMetrics
            ? BuildPaneMetricsSummary(view.PlotPanes)
            : null;
        if (useFanFooter)
        {
            left.Children.Add(BuildAberrationFanFooterSummary(view, document));
        }
        else if (view.PresentationKind is not (AnalysisPresentationKind.AngleVsImageHeight or AnalysisPresentationKind.VignettingDiagram))
        {
            if (paneMetrics is null)
            {
                left.Children.Add(resultSummary);
            }
            else if (visibleRows.Length == 0)
            {
                left.Children.Add(paneMetrics);
            }
            else
            {
                var summaryBody = new Grid
                {
                    RowDefinitions = new RowDefinitions("Auto,Auto")
                };
                summaryBody.Children.Add(resultSummary);
                Grid.SetRow(paneMetrics, 1);
                summaryBody.Children.Add(paneMetrics);
                left.Children.Add(summaryBody);
            }
        }

        // Analysis-specific summaries occupy only the left region. Keep the brand
        // and document controls, typography and full-height layout shared.
        var summary = !overlay && view.PresentationKind == AnalysisPresentationKind.FieldCurvatureAndDistortion
            ? BuildFieldCurvatureAndDistortionSummary(view, generatedAt) : left;
        return PlotCaption.Create(summary, document, "AnalysisCompanyLogo");
    }

    private static string ConfigurationCaption(AnalysisViewDto view)
    {
        if (view.ConfigurationScope is not { } scope) return "";
        var label = scope.Selection == "All" ? $"所有 · {scope.TotalCount}"
            : scope.Selection == "Current" ? $"当前的 · {scope.ConfigurationNumbers[0]} / {scope.TotalCount}"
            : $"{scope.ConfigurationNumbers[0]} / {scope.TotalCount}";
        return "结构：" + label;
    }

    private static Control BuildFieldCurvatureAndDistortionSummary(
        AnalysisViewDto view,
        DateTimeOffset generatedAt)
    {
        var curvaturePane = view.PlotPanes.ElementAtOrDefault(0);
        var distortionPane = view.PlotPanes.ElementAtOrDefault(1);
        var model = view.Rows.FirstOrDefault(row => row.Metric == "畸变.畸变模型")?.Value;
        var distortionTitle = model switch
        {
            "f-tan" => "F-Tan(Theta) 畸变",
            "f-theta" => "F-Theta 畸变",
            "smia-tv" => "SMIA-TV 畸变",
            _ => "畸变"
        };
        var content = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*"),
            RowDefinitions = new RowDefinitions("Auto,Auto")
        };
        AddHeader("场曲", 0);
        AddHeader(distortionTitle, 1);
        AddBody(new[]
        {
            generatedAt.LocalDateTime.ToString("yyyy/M/d"),
            MaximumFieldSummary(curvaturePane),
            CurvatureSummary("弧矢场曲", "场曲.最大弧矢场曲 (mm)"),
            CurvatureSummary("子午场曲", "场曲.最大子午场曲 (mm)"),
            "图例对应于波长"
        }, 0);
        var distortion = MaximumPaneCoordinate(distortionPane, useX: true);
        var distortionUnit = distortionPane?.Series.FirstOrDefault()?.XUnit ?? AnalysisAxisUnit.Unspecified;
        AddBody(new[]
        {
            generatedAt.LocalDateTime.ToString("yyyy/M/d"),
            MaximumFieldSummary(distortionPane),
            $"最大畸变 = {FormatFooterNumber(distortion, "0.0000")}{(distortionUnit == AnalysisAxisUnit.Percent ? "" : " ")}{FooterUnit(distortionUnit)}"
        }, 1);

        return content;

        string CurvatureSummary(string label, string metric)
        {
            var value = view.Rows.FirstOrDefault(row => row.Metric == metric)?.Value;
            var number = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                && double.IsFinite(parsed) ? parsed : (double?)null;
            return $"{label} = {FormatFooterNumber(number, "0.0000")} 毫米";
        }

        void AddHeader(string title, int column)
        {
            var text = new TextBlock
            {
                Text = title,
                FontSize = AnalysisFooterTitleSize,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4, 4),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            text.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextPrimary);
            var header = new Border
            {
                BorderThickness = new Thickness(column == 0 ? 0 : 1, 0, 0, 1),
                Child = text
            };
            header.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
            Grid.SetColumn(header, column);
            content.Children.Add(header);
        }

        void AddBody(IEnumerable<string> lines, int column)
        {
            var body = new StackPanel { Spacing = 1, Margin = new Thickness(16, 6) };
            foreach (var line in lines)
            {
                var text = new TextBlock
                {
                    Text = line,
                    FontSize = AnalysisFooterTextSize,
                    TextWrapping = TextWrapping.Wrap
                };
                text.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextPrimary);
                body.Children.Add(text);
            }
            var bodyBorder = new Border
            {
                BorderThickness = new Thickness(column == 0 ? 0 : 1, 0, 0, 0),
                Child = body
            };
            bodyBorder.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
            Grid.SetColumn(bodyBorder, column);
            Grid.SetRow(bodyBorder, 1);
            content.Children.Add(bodyBorder);
        }
    }

    private static string MaximumFieldSummary(AnalysisPlotPaneDto? pane)
    {
        var unit = pane?.Series.FirstOrDefault()?.YUnit ?? AnalysisAxisUnit.Unspecified;
        return $"最大视场是 {FormatFooterNumber(MaximumPaneCoordinate(pane, useX: false), "0.000")} {FooterUnit(unit)}。";
    }

    private static double? MaximumPaneCoordinate(AnalysisPlotPaneDto? pane, bool useX)
    {
        var first = pane?.Series.FirstOrDefault();
        if (first is null)
        {
            return null;
        }
        var unit = useX ? first.XUnit : first.YUnit;
        return pane!.Series.SelectMany(series => series.Points
                .Select(point => useX ? point.X : point.Y)
                .Where(double.IsFinite)
                .Select(value => (double?)Math.Abs(AnalysisAxisFormatting.Convert(
                    value, useX ? series.XUnit : series.YUnit, unit))))
            .DefaultIfEmpty(null)
            .Max();
    }

    private static string FormatFooterNumber(double? value, string format) =>
        value?.ToString(format, CultureInfo.InvariantCulture) ?? "—";

    private static string FooterUnit(AnalysisAxisUnit unit) => unit switch
    {
        AnalysisAxisUnit.Millimeter => "毫米",
        AnalysisAxisUnit.Degree => "度",
        _ => AnalysisAxisFormatting.UnitSymbol(unit)
    };

    private static Control BuildAberrationFanFooterSummary(
        AnalysisViewDto view,
        OpticalDocumentSnapshot document)
    {
        var sourceUnit = view.PlotPanes.SelectMany(pane => pane.Series)
            .FirstOrDefault()?.YUnit ?? AnalysisAxisUnit.Unspecified;
        var displayUnit = AnalysisAxisFormatting.CanConvert(sourceUnit, AnalysisAxisUnit.Micrometer)
            ? AnalysisAxisUnit.Micrometer
            : sourceUnit;
        var maximumScale = view.PlotPanes
            .Where(pane => pane.Series.Count > 0)
            .SelectMany(pane => new[] { pane.PlotOptions.YMinimum, pane.PlotOptions.YMaximum }
                .Where(value => value.HasValue && double.IsFinite(value.Value))
                .Select(value => Math.Abs(AnalysisAxisFormatting.Convert(
                    value!.Value, pane.Series[0].YUnit, displayUnit))))
            .DefaultIfEmpty(0)
            .Max();
        var scaleUnit = displayUnit == AnalysisAxisUnit.Wave
            ? "Waves"
            : AnalysisAxisFormatting.UnitSymbol(displayUnit);
        var scale = new TextBlock
        {
            Text = $"最大缩放比例：± {maximumScale.ToString("0.000", CultureInfo.InvariantCulture)} {scaleUnit}",
            FontSize = AnalysisFooterTextSize,
            TextWrapping = TextWrapping.Wrap
        };
        scale.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextPrimary);

        var legend = new WrapPanel();
        var wavelengths = view.PlotPanes.FirstOrDefault()?.Series
            .GroupBy(series => string.IsNullOrWhiteSpace(series.LegendKey) ? series.Name : series.LegendKey,
                StringComparer.Ordinal)
            .Select(group => group.First()) ?? Enumerable.Empty<AnalysisSeriesDto>();
        foreach (var series in wavelengths)
        {
            var brush = SeriesBrush(series);
            legend.Children.Add(new Border
            {
                BorderBrush = brush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 0, 0, 2),
                Margin = new Thickness(0, 2, 4, 2),
                MinWidth = 82,
                Child = new TextBlock
                {
                    Text = PupilWavelengthLabel(series.LegendLabel is { Length: > 0 }
                        ? series.LegendLabel : series.Name),
                    Foreground = brush,
                    FontSize = AnalysisFooterTextSize,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { ProductFonts.NumericClass }
                }
            });
        }

        var surfaceValue = view.Rows.FirstOrDefault(row => row.Metric == "表面序号")?.Value;
        var surfaceLabel = int.TryParse(surfaceValue, NumberStyles.Integer, CultureInfo.InvariantCulture,
            out var surfaceNumber)
                ? surfaceNumber < 0 || surfaceNumber == document.SurfaceCount - 1
                    ? "像面"
                    : surfaceNumber.ToString(CultureInfo.InvariantCulture)
                : "—";
        var surface = new TextBlock
        {
            Text = $"面：{surfaceLabel}",
            FontSize = AnalysisFooterTextSize
        };
        surface.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextPrimary);
        return new StackPanel { Spacing = 2, Children = { scale, legend, surface } };
    }

    private static Control BuildPupilAberrationTitleBlock(
        AnalysisViewDto view,
        DateTimeOffset generatedAt)
    {
        var maximumScale = view.PlotPanes
            .SelectMany(pane => new[]
            {
                Math.Abs(pane.PlotOptions.YMinimum ?? 0),
                Math.Abs(pane.PlotOptions.YMaximum ?? 0)
            })
            .DefaultIfEmpty(0)
            .Max();
        var wavelengths = view.PlotPanes.FirstOrDefault()?.Series
            .GroupBy(series => series.Name, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToArray()
            ?? Array.Empty<AnalysisSeriesDto>();

        var wavelengthLegend = new WrapPanel();
        foreach (var series in wavelengths)
        {
            var brush = SeriesBrush(series);
            wavelengthLegend.Children.Add(new Border
            {
                BorderBrush = brush,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(0, 0, 0, 3),
                Margin = new Thickness(0, 2, 12, 2),
                MinWidth = 82,
                Child = new TextBlock
                {
                    Text = PupilWavelengthLabel(series.Name),
                    Foreground = brush,
                    FontSize = DisplayTypography.BodySmall,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { ProductFonts.NumericClass }
                }
            });
        }

        var body = new StackPanel
        {
            Spacing = 3,
            Margin = new Thickness(16, 10),
            Children =
            {
                new TextBlock
                {
                    Text = generatedAt.LocalDateTime.ToString("yyyy/M/d"),
                    FontSize = DisplayTypography.RibbonText
                },
                new TextBlock
                {
                    Text = $"最大缩放比例： ± {maximumScale.ToString("0.00E+00", CultureInfo.InvariantCulture)} Percent.",
                    FontSize = DisplayTypography.BodySmall,
                    TextWrapping = TextWrapping.Wrap,
                    Classes = { ProductFonts.NumericClass }
                },
                wavelengthLegend,
                new TextBlock
                {
                    Text = "面：像面",
                    FontSize = DisplayTypography.RibbonText
                }
            }
        };
        var bodyTextBlocks = body.Children.OfType<TextBlock>().ToArray();
        if (bodyTextBlocks.FirstOrDefault() is TextBlock generatedAtText)
        {
            generatedAtText.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextMuted);
        }

        foreach (var textBlock in bodyTextBlocks.Skip(1))
        {
            textBlock.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextPrimary);
        }

        var content = new AdaptiveCaptionGrid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            MinHeight = AnalysisFooterHeight
        };
        var header = new Border
        {
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = new TextBlock
            {
                Text = view.Name,
                FontSize = DisplayTypography.SectionTitle,
                FontWeight = FontWeight.SemiBold,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(4),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        if (header.Child is TextBlock headerText)
        {
            headerText.BindThemeResource(TextBlock.ForegroundProperty, ThemeResourceBindings.TextPrimary);
        }

        header.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        content.Children.Add(header);
        Grid.SetRow(body, 1);
        content.Children.Add(body);

        var result = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 1),
            Child = content
        };
        result.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Surface);
        result.BindThemeResource(Border.BorderBrushProperty, ThemeResourceBindings.Border);
        return result;
    }

    private static string PupilWavelengthLabel(string name)
    {
        var valueText = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? name;
        return double.TryParse(
            valueText,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var wavelength)
                ? wavelength.ToString("0.000", CultureInfo.InvariantCulture)
                : valueText;
    }

    private static CompactAnalysisSummary? BuildCompactAnalysisSummary(AnalysisViewDto view)
    {
        if (view.SurfaceSummary is { } surfaceSummary)
            return new(view.Name, UiLocalization.Format("表面 {0}；采样 {1}；有效点 {2}", surfaceSummary.SurfaceIndex, surfaceSummary.Sampling, surfaceSummary.ValidSamples)
                + Environment.NewLine + UiLocalization.Format("范围：{0} 至 {1}",
                    AnalysisAxisFormatting.FormatValue(surfaceSummary.Minimum, surfaceSummary.Unit), AnalysisAxisFormatting.FormatValue(surfaceSummary.Maximum, surfaceSummary.Unit)));
        if (view.TelecentricitySummary is { } telecentricity)
            return new CompactAnalysisSummary(view.Name,
                $"{UiLocalization.Text("物方最大远心角 (°)")}: {NumericDisplayFormatter.Format(telecentricity.MaximumObjectAngleDegrees)}"
                + Environment.NewLine
                + $"{UiLocalization.Text("像方最大远心角 (°)")}: {NumericDisplayFormatter.Format(telecentricity.MaximumImageAngleDegrees)}");

        string Row(string metric) => FindRowText(view, metric, "—");
        string WithUnit(string metric, string unit) => Row(metric) is var value && value != "—" ? value + unit : "—";

        if (view.DiffractionEnergySummary is { } energy)
        {
            var wavelength = NumericDisplayFormatter.Format(energy.MinimumWavelengthMicrometers)
                + (energy.WavelengthCount > 1 ? "–" + NumericDisplayFormatter.Format(energy.MaximumWavelengthMicrometers) : "");
            var reference = UiLocalization.Text(energy.Reference switch { "centroid" => "质心", "chief" => "主光线", "vertex" => "顶点", _ => energy.Reference });
            var sampling = $"{energy.ActualPupilSampling} × {energy.ActualPupilSampling}";
            if (energy.RequestedPupilSampling != energy.ActualPupilSampling)
                sampling = $"{energy.RequestedPupilSampling} × {energy.RequestedPupilSampling} → " + sampling;
            var unit = energy.DistanceUnit == AnalysisAxisUnit.Milliradian ? "mrad" : "µm";
            var lines = new List<string>
            {
                $"{UiLocalization.Text("波长")}：{wavelength} µm    {UiLocalization.Text("视场")}：{energy.FieldCount}",
                $"{UiLocalization.Text("参照")}：{reference}    {UiLocalization.Text("最大距离")}：{NumericDisplayFormatter.Format(energy.MaximumDistance)} {unit}",
                $"{UiLocalization.Text("瞳面采样")}：{sampling}"
            };
            if (energy.SamplingValidated && energy.RelativeRmsChange is { } change && energy.RelativeRmsTarget is { } target)
                lines.Add($"{UiLocalization.Text("采样收敛")}：{change * 100:0.####}%    {UiLocalization.Text("目标")} ≤ {target * 100:0.####}%");
            return new CompactAnalysisSummary(view.Name, string.Join(Environment.NewLine, lines));
        }

        if (view.PresentationKind == AnalysisPresentationKind.RmsFieldMap && view.Series.FirstOrDefault() is { } rmsMap)
        {
            var xCount = rmsMap.Points.Select(point => point.X).Distinct().Count();
            var yCount = rmsMap.Points.Select(point => point.Y).Distinct().Count();
            var fieldUnit = rmsMap.XUnit == AnalysisAxisUnit.Degree ? "°" : "mm";
            var (metric, unit) = rmsMap.ValueUnit switch
            {
                AnalysisAxisUnit.Wave => ("波前 RMS", "波"),
                AnalysisAxisUnit.Milliradian => ("点列 RMS 半径", "mrad"),
                _ => ("点列 RMS 半径", "mm")
            };
            string Format(double? number) => number?.ToString("0.######", CultureInfo.InvariantCulture) ?? "—";
            return new CompactAnalysisSummary(view.Name, string.Join(Environment.NewLine,
                $"视场半宽：X {Format(view.PlotOptions.XMaximum)} {fieldUnit}，Y {Format(view.PlotOptions.YMaximum)} {fieldUnit}",
                $"采样：{xCount} × {yCount}    显示网格：{xCount - 1} × {yCount - 1}",
                $"{metric}：{Format(rmsMap.ValueMinimum)}–{Format(rmsMap.ValueMaximum)} {unit}"));
        }

        if (view.PresentationKind == AnalysisPresentationKind.MtfGrid)
        {
            var frequency = Row("地图空间频率");
            return new CompactAnalysisSummary(view.Name, string.Join(Environment.NewLine,
                $"视场：{Row("视场位置")}    波长：{Row("波长范围")}",
                frequency == "—" ? $"显示：{Row("显示数据")}" : $"空间频率：{frequency}    显示：{Row("显示数据")}",
                $"采样：{Row("计算采样")}    结果网格：{Row("结果网格")}",
                $"数据范围：{Row("网格最小值")}–{Row("网格最大值")}"
                    + (frequency == "—" ? "" : $"    色标：{Row("色标范围")}")));
        }

        if (view.PresentationKind == AnalysisPresentationKind.Mtf && Row("视场扫描频率") is var frequencies && frequencies != "—")
        {
            return new CompactAnalysisSummary(view.Name, string.Join(Environment.NewLine,
                $"波长：{WithUnit("波长范围", " µm")}",
                $"空间频率：{frequencies} {Row("频率单位")}",
                "T 子午 · S 弧矢"));
        }

        if (view.PresentationKind == AnalysisPresentationKind.GridDistortion)
        {
            return new CompactAnalysisSummary("网格畸变", string.Join(Environment.NewLine,
                $"视场：{Row("视场全宽")} × {Row("视场全高")} {Row("视场单位")}",
                $"像面：{Row("像面全宽")} × {Row("像面全高")} {Row("像面单位")}",
                $"最大畸变：{WithUnit("最大畸变 (%)", "%")}    SMIA TV 畸变：{WithUnit("SMIA-TV 畸变 (%)", "%")}",
                $"缩放：{WithUnit("畸变显示缩放", "×")}    波长：{WithUnit("分析波长 (µm)", " µm")}"));
        }

        if (view.PresentationKind == AnalysisPresentationKind.ContrastLossMap)
        {
            var sampling = Row("采样");
            var rangeMaximum = NumericDisplayFormatter.Format(ContrastLossColorMaximum(view));
            return new CompactAnalysisSummary("对比度损失图", string.Join(Environment.NewLine,
                $"波长：{WithUnit("分析波长 (µm)", " µm")}    视场：({Row("视场 X")}, {Row("视场 Y")}) {Row("视场单位")}",
                $"空间频率：{Row("空间频率")} {Row("频率单位")}    瞳面采样：{sampling} × {sampling}",
                $"绘图范围：0.0000–{rangeMaximum}",
                $"子午 MTF：{Row("子午 MTF")}    弧矢 MTF：{Row("弧矢 MTF")}    衍射极限：{Row("衍射极限 MTF")}"));
        }

        if (view.PresentationKind == AnalysisPresentationKind.YYbar)
        {
            var lines = new List<string>();
            if (view.PlotOptions.XMinimum is { } min && view.PlotOptions.XMaximum is { } max && max > min)
            {
                var span = (max - min).ToString("F3", CultureInfo.InvariantCulture);
                lines.Add($"图框边长：{span} mm");
            }
            lines.Add($"第一面：{FindRowText(view, "第一面", "—")}");
            lines.Add($"最后面：{FindRowText(view, "最后面", "—")}");
            lines.Add($"波长：{FindRowText(view, "波长 (µm)", "—")} µm");
            return new CompactAnalysisSummary("Y–Ybar 图", string.Join(Environment.NewLine, lines));
        }

        if (view.PresentationKind == AnalysisPresentationKind.VignettingDiagram)
            return new CompactAnalysisSummary("渐晕图", string.Empty);

        if (view.PresentationKind == AnalysisPresentationKind.Interferogram)
        {
            var data = view.InterferogramSummary;
            static string Number(double? value, string format) => value is { } finite && double.IsFinite(finite)
                ? finite.ToString(format, CultureInfo.InvariantCulture) : "—";
            var fieldUnit = data?.FieldUnit switch
            {
                AnalysisAxisUnit.Degree => "°",
                AnalysisAxisUnit.Millimeter => "mm",
                _ => "—"
            };
            var field = data?.FieldX is { } x && double.IsFinite(x) && Math.Abs(x) > 1e-12
                ? $"(X={Number(x, "0.00")}, Y={Number(data.FieldY, "0.00")})"
                : data?.FieldX is { } zero && double.IsFinite(zero)
                    ? Number(data.FieldY, "0.00") : "—";
            var surface = data?.IsImageSurface == true ? "像面"
                : data?.SurfaceNumber?.ToString(CultureInfo.InvariantCulture) ?? "—";
            return new CompactAnalysisSummary("干涉图", string.Join(Environment.NewLine,
                $"{Number(data?.WavelengthMicrometers, "0.0000")} µm 对于 {field} {fieldUnit}",
                $"峰谷 = {Number(data?.PeakToValleyWaves, "0.0000")} 个波长，条纹数/波长 = {Number(data?.ScaleFactor, "0.####")}",
                $"面：{surface}",
                $"出瞳直径：{Number(data?.ExitPupilDiameterMillimeters, "0.0000E+00")} 毫米",
                $"X倾斜 = {Number(data?.XTilt, "0.####")}，Y倾斜 = {Number(data?.YTilt, "0.####")}"));
        }

        if (view.PresentationKind == AnalysisPresentationKind.FootprintDiagram)
        {
            var surfaceNumber = FindRowText(view, "表面序号", "0");
            var surfaceLabel = FindRowText(view, "表面标注", string.Empty);
            var rayXMinimum = FindRowText(view, "光线 X 最小", "0");
            var rayXMaximum = FindRowText(view, "光线 X 最大", "0");
            var rayYMinimum = FindRowText(view, "光线 Y 最小", "0");
            var rayYMaximum = FindRowText(view, "光线 Y 最大", "0");
            var maximumRadius = FindRowText(view, "最大半径", "0");
            var wavelengths = FindRowText(view, "波长 (µm)", "0");
            var colorBasis = FindRowText(view, "颜色显示", "field");
            var legendMeaning = string.Equals(colorBasis, "field", StringComparison.OrdinalIgnoreCase)
                ? "图例对应于视场位置"
                : "图例对应于波长";
            var surfaceText = string.IsNullOrWhiteSpace(surfaceLabel)
                ? $"面 {surfaceNumber}:"
                : $"面 {surfaceNumber}: {surfaceLabel}";
            return new CompactAnalysisSummary(
                "光迹图",
                $"{surfaceText}{Environment.NewLine}"
                + $"光线 X 最小 = {rayXMinimum}    光线 X 最大 = {rayXMaximum}{Environment.NewLine}"
                + $"光线 Y 最小 = {rayYMinimum}    光线 Y 最大 = {rayYMaximum}{Environment.NewLine}"
                + $"最大半径 = {maximumRadius}    波长 = {wavelengths}{Environment.NewLine}"
                + legendMeaning);
        }

        if (view.PresentationKind == AnalysisPresentationKind.HuygensPsfCrossSection)
        {
            var direction = Row("截面方向") switch { "X" => " · X 截面", "Y" => " · Y 截面", "Both" => " · X/Y 截面", _ => "" };
            var afocal = Row("图心单位") == "mrad";
            var span = afocal ? $"角域宽度：{WithUnit("角域宽度 (mrad)", " mrad")}" : $"像宽：{WithUnit("像的尺寸 (µm)", " µm")}";
            var centerReference = Row("使用质心") == "True" ? "几何质心" : "主光线";
            return new CompactAnalysisSummary("惠更斯 PSF 截面图" + direction, string.Join(Environment.NewLine,
                $"波长：{Row("波长范围")}    视场：(X {Row("视场 X")}, Y {Row("视场 Y")}) {Row("视场单位")}",
                span,
                $"斯特列尔比：{Row("峰值斯特列尔比")}",
                $"中心坐标（{centerReference}）：(X {Row("图心 X")}, Y {Row("图心 Y")}) {Row("图心单位")}"));
        }

        if (IsHuygensPsfView(view))
        {
            var data = view.PsfImageSummary;
            string Number(double? value) => value is { } finite && double.IsFinite(finite)
                ? NumericDisplayFormatter.Format(finite, CultureInfo.InvariantCulture) : "—";
            string Coordinate(double? value) => value is { } finite && double.IsFinite(finite) && data is not null
                ? AnalysisAxisFormatting.FormatValue(finite, data.CoordinateUnit, CultureInfo.InvariantCulture) : "—";
            var width = data?.CoordinateUnit == AnalysisAxisUnit.Milliradian ? "角域宽度" : "像宽";
            return new CompactAnalysisSummary(UiLocalization.Text(view.PlotOptions.Title), UiLocalization.AnalysisReport(string.Join(Environment.NewLine,
                $"波长：{data?.WavelengthRange ?? "—"}",
                $"归一化视场 Hy：{Number(data?.NormalizedFieldY)}    {UiLocalization.Text(width)}：{Coordinate(data?.Extent)}",
                $"斯特列尔比：{Number(data?.Strehl)}",
                $"质心偏移（相对主光线）：X {Coordinate(data?.CentroidX)}, Y {Coordinate(data?.CentroidY)}")));
        }

        if (IsFoucaultView(view))
        {
            var wavelength = FindRowText(view, "分析波长", "0");
            var field = FindRowText(view, "归一化视场 Hy", "0");
            var knife = FindRowText(view, "刀口", "水平线上");
            var position = FindRowText(view, "刀口位置", "0");
            var positionUnit = "µm";
            if (view.FoucaultSummary is { } knifeSummary)
            {
                position = knifeSummary.KnifePosition.ToString("0.######", CultureInfo.InvariantCulture);
                positionUnit = AnalysisAxisFormatting.UnitSymbol(knifeSummary.KnifeUnit);
            }
            var axis = FindRowText(view, "刀口轴", "Y");
            var sampling = FindRowText(view, "采样", "32 x 32");
            return new CompactAnalysisSummary(
                "傅科分析",
                $"{wavelength} µm，视场 Hy = {field}{Environment.NewLine}"
                + $"刀口：{knife}，{axis} = {position} {positionUnit}{Environment.NewLine}"
                + $"取样：{sampling}");
        }

        if (IsWavefrontMapView(view))
        {
            var wavelength = FindRowText(view, "分析波长", "0");
            var field = FindRowText(view, "归一化视场 Hy", "0");
            var peakToValley = FindRowText(view, "波峰到波谷", "0");
            var rms = FindRowText(view, "RMS 波数", "0");
            var surface = FindRowText(view, "表面标注", "像面");
            var pupilDiameter = FindRowText(view, "出瞳直径", "0");
            return new CompactAnalysisSummary(
                "波前函数",
                $"{wavelength} µm，视场 Hy = {field}{Environment.NewLine}"
                + $"波峰到波谷 = {peakToValley} 波，RMS = {rms} 波{Environment.NewLine}"
                + $"面：{surface}{Environment.NewLine}"
                + $"出瞳直径：{pupilDiameter} mm");
        }

        if (IsFullFieldAberrationView(view))
        {
            var aberration = FindRowText(view, "像差", "离焦");
            var wavelength = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("波长", StringComparison.Ordinal))?.Value ?? "0";
            var decomposition = FindRowText(view, "分解", "Zernike项");
            var maximumTerm = FindRowText(view, "最大项", "37");
            var mean = FindRowText(view, "平均", "0");
            var display = FindRowText(view, "显示", "绝对值");
            var shape = FindRowText(view, "视场形状", "椭圆");
            var minimum = FindRowText(view, "绘图范围最小值", "0");
            var maximum = FindRowText(view, "绘图范围最大值", "0");
            return new CompactAnalysisSummary(
                aberration,
                $"波长：{wavelength} µm{Environment.NewLine}"
                + $"分解：{decomposition}    最大项：{maximumTerm}{Environment.NewLine}"
                + $"平均：{mean} 波长{Environment.NewLine}"
                + $"显示：{display}    视场：{shape}{Environment.NewLine}"
                + $"绘图范围：从 {minimum} 到 {maximum}");
        }

        if (view.PresentationKind == AnalysisPresentationKind.AxialAberration)
        {
            var shortest = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("短波长", StringComparison.Ordinal))?.Value ?? "0";
            var longest = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("长波长", StringComparison.Ordinal))?.Value ?? "0";
            return new CompactAnalysisSummary(
                "轴向像差",
                $"波长：从 {shortest} 到 {longest} µm{Environment.NewLine}"
                + "图例对应于波长");
        }

        if (view.PresentationKind == AnalysisPresentationKind.LateralColor)
        {
            var shortest = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("短波长", StringComparison.Ordinal))?.Value ?? "0";
            var longest = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("长波长", StringComparison.Ordinal))?.Value ?? "0";
            var realRays = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("使用实际光线", StringComparison.Ordinal))?.Value;
            var rayText = string.Equals(realRays, "True", StringComparison.OrdinalIgnoreCase)
                ? "使用实际光线。"
                : "使用近轴光线。";
            return new CompactAnalysisSummary(
                "垂轴色差",
                $"短波长：{shortest} µm{Environment.NewLine}"
                + $"长波长：{longest} µm{Environment.NewLine}"
                + rayText);
        }

        if (view.PresentationKind == AnalysisPresentationKind.ColorFocusShift)
        {
            var data = view.ColorFocusShiftSummary;
            string Value(double? value) => value is { } number && double.IsFinite(number) && data is not null
                ? AnalysisAxisFormatting.FormatValue(number, data.Unit, CultureInfo.InvariantCulture) : "—";
            var lines = new List<string> { $"最大焦移变化：{Value(data?.MaximumChange)}" };
            if (data?.DiffractionLimitChange is { } diffractionLimit)
                lines.Add($"衍射极限变化：{Value(diffractionLimit)}");
            lines.Add($"光瞳区域：{data?.PupilZone.ToString("0.0000", CultureInfo.InvariantCulture) ?? "—"}");
            return new CompactAnalysisSummary(UiLocalization.Text("色焦移"), UiLocalization.AnalysisReport(string.Join(Environment.NewLine, lines)));
        }

        if (IsStandardSpotView(view) && view.PlotPanes.Any(pane => pane.Metrics is { Count: > 0 }))
        {
            var reference = view.PlotPanes.Select(pane => pane.Footer).FirstOrDefault(text => !string.IsNullOrWhiteSpace(text));
            return new CompactAnalysisSummary(view.Name, reference ?? string.Empty);
        }

        if (IsSeidelDiagramView(view))
        {
            var wavelength = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("波长", StringComparison.Ordinal))?.Value ?? "0";
            var maximum = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("最大像差范围", StringComparison.Ordinal))?.Value ?? "0.1";
            var interval = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("网格线间隔", StringComparison.Ordinal))?.Value ?? "0.01";
            return new CompactAnalysisSummary(
                "赛德尔图",
                $"波长：{wavelength} µm{Environment.NewLine}"
                + $"最大像差范围是 {maximum} 毫米。{Environment.NewLine}"
                + $"网格线相隔 {interval} 毫米。");
        }

        if (view.PresentationKind == AnalysisPresentationKind.MatrixSpot)
        {
            var sourceUnit = view.PlotPanes.SelectMany(pane => pane.Series).FirstOrDefault()?.XUnit
                ?? AnalysisAxisUnit.Unspecified;
            var displayUnit = AnalysisAxisFormatting.CanConvert(sourceUnit, AnalysisAxisUnit.Micrometer)
                ? AnalysisAxisUnit.Micrometer : sourceUnit;
            var unit = AnalysisAxisFormatting.UnitSymbol(displayUnit);
            var scale = view.PlotPanes.Select(pane => pane.PlotOptions).DefaultIfEmpty(view.PlotOptions)
                .Where(options => options.XMinimum.HasValue && options.XMaximum.HasValue)
                .Select(options => AnalysisAxisFormatting.Convert(
                    options.XMaximum!.Value - options.XMinimum!.Value, sourceUnit, displayUnit))
                .DefaultIfEmpty(double.NaN).Max();
            var reference = view.Rows.FirstOrDefault(row =>
                string.Equals(row.Metric, "参考", StringComparison.Ordinal))?.Value ?? "主光线";
            return new CompactAnalysisSummary(
                "矩阵点列图",
                $"{UiLocalization.Format("单位是 {0}。    图例对应于波长", unit)}{Environment.NewLine}"
                + $"缩放标尺：{NumericDisplayFormatter.Format(scale)}    参考：{reference}");
        }

        if (IsConfigurationMatrixSpotView(view))
        {
            var configurationCount = Math.Clamp(
                view.PlotPaneColumns,
                1,
                Math.Max(1, view.PlotPanes.Count));
            var fieldCount = (int)Math.Ceiling(view.PlotPanes.Count / (double)configurationCount);
            var wavelengthCount = view.PlotPanes.Select(pane => pane.Series.Count(series => series.Kind == AnalysisSeriesKind.Scatter)).DefaultIfEmpty(0).Max();
            var units = view.PlotPanes.SelectMany(pane => pane.Series).Select(series => AnalysisAxisFormatting.UnitSymbol(series.XUnit)).Distinct().ToArray();
            var reference = view.Rows.FirstOrDefault(row =>
                string.Equals(row.Metric, "参考", StringComparison.Ordinal))?.Value ?? "主光线";
            return new CompactAnalysisSummary(
                "结构矩阵点列图",
                $"行：视场    列：结构（各格叠加波长）{Environment.NewLine}"
                + $"视场数：{fieldCount} · 结构数：{configurationCount} · 点列图数：{view.PlotPanes.Count}{Environment.NewLine}"
                + $"每格波长数（最多）：{wavelengthCount} · 单位：{string.Join('/', units)} · 参考：{reference}");
        }

        if (view.PresentationKind == AnalysisPresentationKind.FullFieldSpot)
        {
            var summary = view.FullFieldSpotSummary;
            if (summary is null) return new CompactAnalysisSummary("全视场点列图", "暂无摘要数据");
            var unit = AnalysisAxisFormatting.UnitSymbol(summary.Unit);
            var reference = summary.Reference == SpotReferenceKind.ChiefRay ? "主光线" : "质心";
            var legend = summary.ColorGrouping == SpotColorGrouping.Field ? "视场" : "波长";
            var surface = summary.IsImageSurface ? "像面" : summary.SurfaceNumber.ToString(CultureInfo.InvariantCulture);
            return new CompactAnalysisSummary(
                "全视场点列图",
                $"面：{surface}    单位是 {unit}。    图例对应于{legend}{Environment.NewLine}"
                + $"RMS 半径：{summary.RmsRadius.ToString("F2", CultureInfo.InvariantCulture)}{Environment.NewLine}"
                + $"GEO 半径：{summary.GeometricRadius.ToString("F2", CultureInfo.InvariantCulture)}{Environment.NewLine}"
                + $"缩放标尺：{summary.ScaleBar.ToString("F2", CultureInfo.InvariantCulture)}    参考：{reference}");
        }

        if (view.PresentationKind == AnalysisPresentationKind.FieldCurvature)
        {
            var curvatureMaximumField = FindMaximumFieldRow(view);
            var sagittalFieldCurvature = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("最大弧矢场曲", StringComparison.Ordinal));
            var tangentialFieldCurvature = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("最大子午场曲", StringComparison.Ordinal));
            var maximumImageDelta = view.Rows.FirstOrDefault(row =>
                row.Metric.Contains("最大像面偏移", StringComparison.Ordinal));
            var curvatureLines = new List<string>();
            AddMaximumFieldLine(curvatureLines, curvatureMaximumField);
            if (sagittalFieldCurvature is not null)
            {
                curvatureLines.Add($"弧矢场曲 = {sagittalFieldCurvature.Value} mm");
            }

            if (tangentialFieldCurvature is not null)
            {
                curvatureLines.Add($"子午场曲 = {tangentialFieldCurvature.Value} mm");
            }

            if (maximumImageDelta is not null)
            {
                curvatureLines.Add($"最大像面偏移 = {maximumImageDelta.Value} mm");
            }

            return new CompactAnalysisSummary(
                "场曲",
                curvatureLines.Count == 0 ? "暂无摘要数据" : string.Join(Environment.NewLine, curvatureLines));
        }

        return null;
    }

    private static AnalysisRowDto? FindMaximumFieldRow(AnalysisViewDto view)
    {
        return view.Rows.FirstOrDefault(row =>
            row.Metric.Contains("最大视场", StringComparison.Ordinal)
            || row.Metric.Contains("最大物高", StringComparison.Ordinal)
            || row.Metric.Contains("最大像高", StringComparison.Ordinal));
    }

    private static void AddMaximumFieldLine(ICollection<string> lines, AnalysisRowDto? maximumField)
    {
        if (maximumField is null)
        {
            return;
        }

        var fieldUnit = maximumField.Metric.Contains("deg", StringComparison.OrdinalIgnoreCase)
            ? " 度"
            : " mm";
        lines.Add($"最大视场 = {maximumField.Value}{fieldUnit}");
    }

    private sealed record CompactAnalysisSummary(string Title, string Lines);
}

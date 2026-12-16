using System.Globalization;
using System.Reflection;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class AnalysisPanel
{
    private IReadOnlyList<AnalysisParameterDescriptor> _parameterDescriptors = [];
    private static readonly System.Text.Json.JsonSerializerOptions SettingsJsonOptions = new()
    {
        WriteIndented = true
    };

    private void RebuildParameterPanel()
    {
        if (AnalysisKey is "Physical Optics Propagation" or "Geometric Image Analysis") _parameterPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (_parameterAutoApply.Parent is Panel previousFooter)
            previousFooter.Children.Remove(_parameterAutoApply);
        _parameterPanel.Children.Clear();
        _parameterControls.Clear();
        _parameterDescriptors = _analyses.GetParameters(AnalysisName, _settings);
        var configuration = _parameterDescriptors.FirstOrDefault(parameter => parameter.Key == AnalysisConfigurationSelection.Key);
        if (configuration is not null)
        {
            var row = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("120,210"),
                RowDefinitions = new RowDefinitions("34"),
                Margin = new Thickness(0, 0, 0, 6),
                Name = "AnalysisConfigurationSetting"
            };
            AddSpotSetting(row, configuration, 0, 0, 1);
            var selector = (ComboBox)_parameterControls[configuration.Key];
            selector.Name = "AnalysisConfigurationSelector";
            selector.SelectionChanged += (_, _) =>
            {
                _settings = CaptureParameterSettings();
                RebuildParameterPanel();
                if (_parameterAutoApply.IsChecked != true)
                    _operationStatus.MarkStale("设置已更改，请同步");
            };
            _parameterPanel.Children.Add(row);
        }
        var descriptors = _parameterDescriptors.Where(parameter => parameter.Key != AnalysisConfigurationSelection.Key).ToArray();
        if (AnalysisKey == "MTF")
        {
            _parameterPanel.Children.Add(BuildReferenceStyleSettings(descriptors,
                ["Sampling", "MaximumFrequency", "Type", "UsePolarization"],
                ["WavelengthNumber", "FieldNumber", "SurfaceNumber", "ShowDiffractionLimit"],
                stackColumnsWhenNarrow: true));
            return;
        }
        if (string.Equals(AnalysisKey, "Full Field Spot Diagram", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildFullFieldSpotSettings(descriptors));
            return;
        }
        if (string.Equals(AnalysisKey, "Matrix Spot Diagram", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildMatrixSpotSettings(descriptors));
            return;
        }
        if (AnalysisKey is "Spot Diagram"
            or "Configuration Matrix Spot Diagram")
        {
            _parameterPanel.Children.Add(BuildSpotDiagramSettings(descriptors));
            return;
        }
        if (string.Equals(AnalysisKey, "Through Focus", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildThroughFocusSettings(descriptors));
            return;
        }
        if (string.Equals(AnalysisKey, "Angle vs Image Height", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildReferenceStyleSettings(
                descriptors,
                new[] { "FieldDensity" },
                new[] { "WavelengthNumber" }));
            return;
        }
        if (string.Equals(AnalysisKey, "Cardinal Points Data", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildReferenceStyleSettings(
                descriptors,
                new[] { "ReferenceSurfaceNumber" },
                Array.Empty<string?>()));
            return;
        }
        if (string.Equals(AnalysisKey, "Wavefront Map", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildWavefrontMapSettings(descriptors));
            return;
        }
        if (AnalysisKey == "Interferogram")
        {
            _parameterPanel.Children.Add(BuildReferenceStyleSettings(descriptors,
                new[] { "Sampling", "ScaleFactor", "ShowAs", "XTilt", "YTilt", "Beam1", "Beam2", "RefBeamToVertex", "UseExitPupilShape" },
                new[] { "WavelengthNumber", "FieldNumber", "SurfaceNumber", "ConsiderPathLengthDifference", "ContourFormat", "PupilSx", "PupilSy", "PupilSr" }));
            return;
        }
        if (string.Equals(AnalysisKey, "PSF", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildReferenceStyleSettings(
                descriptors,
                new string?[]
                {
                    "Sampling",
                    "Display",
                    "Rotation",
                    "ImageDeltaMicrometers",
                    "FourierSamplingMode",
                    "UsePolarization",
                    "FourierMaximumSampling"
                },
                new[]
                {
                    "WavelengthNumber",
                    "FieldNumber",
                    "Type",
                    "DisplayAs",
                    "SurfaceNumber",
                    "Normalized",
                    "FourierRelativeAccuracy"
                }));
            return;
        }
        if (string.Equals(AnalysisKey, "FFT PSF Cross Section", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildReferenceStyleSettings(
                descriptors,
                new[]
                {
                    "Sampling",
                    "Row",
                    "GraphScaleMicrometers",
                    "UsePolarization",
                    "FourierSamplingMode",
                    "FourierMaximumSampling"
                },
                new[]
                {
                    "WavelengthNumber",
                    "FieldNumber",
                    "Type",
                    "Normalized",
                    "FourierRelativeAccuracy"
                }));
            return;
        }
        if (string.Equals(AnalysisKey, "FFT Line Edge Spread", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildReferenceStyleSettings(
                descriptors,
                new[]
                {
                    "Sampling",
                    "Spread",
                    "GraphScaleMicrometers",
                    "UsePolarization"
                },
                new[]
                {
                    "WavelengthNumber",
                    "FieldNumber",
                    "Type",
                    "UseCoherentPsf"
                }));
            return;
        }
        if (string.Equals(AnalysisKey, "Huygens PSF", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildReferenceStyleSettings(
                descriptors,
                new[]
                {
                    "PupilSampling",
                    "ImageSampling",
                    "ImageDeltaMicrometers",
                    "Rotation",
                    "UsePolarization",
                    "UseCentroid"
                },
                new[]
                {
                    "WavelengthNumber",
                    "FieldNumber",
                    "Type",
                    "DisplayAs",
                    "Normalized",
                    "UseCheckedFocusedPupil"
                }));
            return;
        }
        if (string.Equals(AnalysisKey, "Foucault Analysis", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildReferenceStyleSettings(
                descriptors,
                new[] { "Sampling", "Type", "DisplayAs", "KnifeEdge", "DataSource" },
                new string?[]
                {
                    "WavelengthNumber",
                    "FieldNumber",
                    null,
                    "YPositionMicrometers",
                    "UsePolarization"
                }));
            if (_parameterControls.GetValueOrDefault("UsePolarization") is Control polarization)
            {
                const string help = "使用系统 Jones 输入；非偏振光分别传播 X/Y 电场后按强度合成。GRIN、吸收介质界面等未支持的电场运输会明确报错。";
                ToolTip.SetTip(polarization, help);
                AutomationProperties.SetHelpText(polarization, help);
            }
            if (_parameterControls.GetValueOrDefault("YPositionMicrometers") is Control knifePosition)
            {
                const string help = "相对于主光线的刀口位置；水平刀口沿局部 Y，垂直刀口沿局部 X。有焦 FFT 和物理平面传播使用 µm，无焦 FFT 使用 mrad。";
                ToolTip.SetTip(knifePosition, help);
                AutomationProperties.SetHelpText(knifePosition, help);
            }
            return;
        }
        if (string.Equals(AnalysisKey, "Image Simulation", StringComparison.Ordinal))
        {
            _parameterPanel.Children.Add(BuildImageSimulationSettings(descriptors));
            return;
        }

        _parameterPanel.Children.Add(BuildAutomaticTwoColumnSettings(descriptors));
        ConfigureRmsSamplingControls();
        ConfigurePolarizationControls();
        if (AnalysisKey == "Geometric Image Analysis" && _parameterControls.GetValueOrDefault("ScatterRays") is Control scatter)
        {
            const string help = "当前顺序追迹尚不支持统计散射方向；散射损耗近似不能代替散射光线。";
            scatter.IsEnabled = false;
            ToolTip.SetTip(scatter, help); AutomationProperties.SetHelpText(scatter, help);
        }
    }

    private void ConfigurePolarizationControls()
    {
        if (_parameterControls.GetValueOrDefault("UseSystemPolarization") is not CheckBox system) return;
        void Update()
        {
            foreach (var key in new[] { "Jx", "Jy", "XPhase", "YPhase", "Unpolarized" })
                if (_parameterControls.GetValueOrDefault(key) is Control input)
                {
                    input.IsEnabled = system.IsChecked != true;
                    var help = system.IsChecked == true ? "使用系统选项中的偏振输入。" : null;
                    ToolTip.SetTip(input, help); AutomationProperties.SetHelpText(input, help);
                }
        }
        system.IsCheckedChanged += (_, _) => Update(); Update();
    }

    private void ConfigureRmsSamplingControls()
    {
        if (AnalysisKey is not ("RMS vs Field" or "RMS vs Wavelength" or "RMS vs Focus"
            or "RMS Field Map" or "RMS Wavefront vs Field")) return;
        if (_parameterControls.GetValueOrDefault("Method") is not ComboBox method
            || _parameterControls.GetValueOrDefault(AnalysisKey == "RMS Wavefront vs Field" ? "RayDensity" : "NumRings") is not NumericUpDown density)
            return;

        void Update(bool methodChanged)
        {
            var rectangular = string.Equals(method.SelectedItem?.ToString(), "RA", StringComparison.Ordinal);
            var name = rectangular ? "RA 每边点数" : "GQ 径向环数";
            density.Maximum = rectangular ? 1024 : 32;
            if (methodChanged && density.Value is { } value && value > density.Maximum)
                density.Value = density.Maximum;
            AutomationProperties.SetName(density, name);
            var help = rectangular
                ? "每边 N 个点，圆形光瞳外的点不计入。支持 1–1024；总计算预算超限会报错，不会降密度。"
                : "共享 Core 支持 1–32 环；对照 OpticStudio RMS 文档请使用 1–20，并匹配角向点数。";
            ToolTip.SetTip(density, help);
            AutomationProperties.SetHelpText(density, help);
            if (density.Parent is Grid grid)
            {
                var label = grid.Children.OfType<TextBlock>().FirstOrDefault(control =>
                    Grid.GetRow(control) == Grid.GetRow(density) && Grid.GetColumn(control) == Grid.GetColumn(density) - 1);
                if (label is not null) label.Text = name + "：";
            }
            if (_parameterControls.GetValueOrDefault("GaussianAzimuthalSamples") is NumericUpDown angles)
            {
                angles.IsEnabled = !rectangular;
                var reason = rectangular ? "RA 不使用角向点数；该设置仅用于 GQ。" : null;
                ToolTip.SetTip(angles, reason);
                AutomationProperties.SetHelpText(angles, reason);
            }
        }
        method.SelectionChanged += (_, _) => Update(methodChanged: true);
        Update(methodChanged: false);
    }

    private Control BuildAutomaticTwoColumnSettings(
        IReadOnlyList<AnalysisParameterDescriptor> descriptors)
    {
        var keys = descriptors.Select(descriptor => descriptor.Key).ToArray();
        var split = (keys.Length + 1) / 2;
        return BuildReferenceStyleSettings(
            descriptors,
            keys.Take(split).ToArray(),
            keys.Skip(split).ToArray(),
            stackColumnsWhenNarrow: AnalysisKey is "Fourier MTF vs Field" or "Physical Optics Propagation" or "Geometric Image Analysis"
                || _parameterControls.ContainsKey("UseSystemPolarization") || keys.Contains("UseSystemPolarization")
                || WorkbenchAnalysisCatalog.PresentationKind(AnalysisKey) == AnalysisPresentationKind.MtfGrid);
    }

    private Control BuildImageSimulationSettings(
        IReadOnlyList<AnalysisParameterDescriptor> descriptors)
    {
        var byKey = descriptors.ToDictionary(descriptor => descriptor.Key);
        var panel = new StackPanel
        {
            Spacing = 4
        };
        AddSection(
            "源位图设置",
            new[] { "SourceFile", "FieldHeight", "SourceFlip", "SourceRotation" },
            new[] { "Oversampling", "GuardBand", "WavelengthNumber", "FieldNumber" });
        AddSection(
            "网格卷积设置",
            new[] { "NumRays", "PsfGridColumns", "UsePolarization", "ApplyFixedApertures" },
            new[] { "PsfSize", "PsfGridRows", "AberrationMode", "RelativeIllumination" });
        AddSection(
            "探测器和显示设置",
            new string?[] { "DisplayAs", "Reference", "ImageFlip", "CompressFrame", "OutputFile" },
            new string?[] { "PixelSize", "DetectorXPixels", "DetectorYPixels", null, null });

        var separator = new Border
        {
            Height = 1,
            Margin = new Thickness(4, 8, 4, 2)
        };
        separator.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Border);
        panel.Children.Add(separator);
        panel.Children.Add(BuildImageSimulationFooter());
        return panel;

        void AddSection(
            string title,
            IReadOnlyList<string?> leftKeys,
            IReadOnlyList<string?> rightKeys)
        {
            panel.Children.Add(new TextBlock
            {
                Text = $"----- {title} -----",
                FontSize = DisplayTypography.CardTitle,
                FontWeight = FontWeight.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 3)
            });
            var rows = Math.Max(leftKeys.Count, rightKeys.Count);
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,Auto,16,Auto,Auto"),
                HorizontalAlignment = HorizontalAlignment.Left,
                RowDefinitions = new RowDefinitions(
                    string.Join(',', Enumerable.Repeat("34", rows)))
            };
            for (var row = 0; row < rows; row++)
            {
                if (row < leftKeys.Count && leftKeys[row] is { } leftKey)
                {
                    AddSpotSetting(grid, byKey[leftKey], row, 0, 1);
                }

                if (row < rightKeys.Count && rightKeys[row] is { } rightKey)
                {
                    AddSpotSetting(grid, byKey[rightKey], row, 3, 4);
                }
            }

            panel.Children.Add(grid);
        }
    }

    private Control BuildImageSimulationFooter()
    {
        var applyButton = CreateSettingsFooterButton("应用");
        applyButton.Click += async (_, _) => await RunAsync();
        var okButton = CreateSettingsFooterButton("确定");
        okButton.Click += async (_, _) =>
        {
            await RunAsync();
            _settingsHost.IsVisible = false;
        };
        var cancelButton = CreateSettingsFooterButton("取消");
        cancelButton.Click += (_, _) =>
        {
            RebuildParameterPanel();
            _settingsHost.IsVisible = false;
        };
        var saveButton = CreateSettingsFooterButton("保存");
        saveButton.Click += async (_, _) => await SaveSettingsPresetAsync();
        var loadButton = CreateSettingsFooterButton("载入");
        loadButton.Click += async (_, _) => await LoadSettingsPresetAsync();
        var resetButton = CreateSettingsFooterButton("重置");
        resetButton.Click += async (_, _) =>
        {
            _settings = _analyses.MergeSettings(AnalysisName, null);
            RebuildParameterPanel();
            if (_parameterAutoApply.IsChecked == true)
            {
                await RunAsync();
            }
        };
        var footer = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                _parameterAutoApply,
                applyButton,
                okButton,
                cancelButton,
                saveButton,
                loadButton,
                resetButton
            }
        };
        _parameterAutoApply.Margin = new Thickness(3, 8, 8, 4);
        return footer;
    }

    internal static Button CreateSettingsFooterButton(string text) => new()
    {
        Content = text,
        MinWidth = 64,
        Padding = new Thickness(10, 3),
        Margin = new Thickness(2, 4),
        HorizontalContentAlignment = HorizontalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center
    };

    private Control BuildSpotDiagramSettings(
        IReadOnlyList<AnalysisParameterDescriptor> descriptors)
    {
        var leftKeys = new[]
        {
            "RayDensity",
            "Pattern",
            "ColorRaysBy",
            "Reference",
            "UsePolarization",
            "DirectionCosines",
            "ShowAiryDisk"
        };
        var rightKeys = new[]
        {
            "WavelengthNumber",
            "FieldNumber",
            "SurfaceNumber",
            "DisplayScale",
            "PlotScaleMicrometers",
            "ScatterRays",
            "UseSymbols"
        };
        return BuildReferenceStyleSettings(descriptors, leftKeys, rightKeys);
    }

    private Control BuildFullFieldSpotSettings(
        IReadOnlyList<AnalysisParameterDescriptor> descriptors)
    {
        var leftKeys = new[]
        {
            "RayDensity",
            "Pattern",
            "ColorRaysBy",
            "Reference",
            "Magnification",
            "UsePolarization",
            "ShowAiryDisk"
        };
        var rightKeys = new[]
        {
            "WavelengthNumber",
            "FieldNumber",
            "SurfaceNumber",
            "DisplayScale",
            "PlotScaleMicrometers",
            "ScatterRays",
            "UseSymbols"
        };
        return BuildReferenceStyleSettings(descriptors, leftKeys, rightKeys);
    }

    private Control BuildMatrixSpotSettings(
        IReadOnlyList<AnalysisParameterDescriptor> descriptors)
    {
        string?[] leftKeys =
        {
            "RayDensity",
            "Pattern",
            "ColorRaysBy",
            "Reference",
            null,
            "UsePolarization",
            "DirectionCosines",
            "ShowAiryDisk"
        };
        string?[] rightKeys =
        {
            "WavelengthNumber",
            "FieldNumber",
            "SurfaceNumber",
            "DisplayScale",
            "PlotScaleMicrometers",
            "ScatterRays",
            "UseSymbols",
            "IgnoreLateralColor"
        };
        return BuildReferenceStyleSettings(descriptors, leftKeys, rightKeys);
    }

    private Control BuildThroughFocusSettings(
        IReadOnlyList<AnalysisParameterDescriptor> descriptors)
    {
        var leftKeys = new[]
        {
            "RayDensity",
            "Pattern",
            "ColorRaysBy",
            "Reference",
            "DefocusStepMicrometers",
            "UsePolarization",
            "ShowAiryDisk"
        };
        var rightKeys = new[]
        {
            "WavelengthNumber",
            "FieldNumber",
            "SurfaceNumber",
            "DisplayScale",
            "PlotScaleMicrometers",
            "ScatterRays",
            "UseSymbols"
        };
        return BuildReferenceStyleSettings(descriptors, leftKeys, rightKeys);
    }

    private Control BuildWavefrontMapSettings(
        IReadOnlyList<AnalysisParameterDescriptor> descriptors)
    {
        var byKey = descriptors.ToDictionary(descriptor => descriptor.Key);
        var leftKeys = new[]
        {
            "Sampling",
            "Rotation",
            "DisplayScale",
            "Apodization",
            "ReferenceChiefRay",
            "UseExitPupilShape"
        };
        var rightKeys = new[]
        {
            "WavelengthNumber",
            "FieldNumber",
            "SurfaceNumber",
            "DisplayAs",
            "RemoveTilt"
        };
        return BuildReferenceStyleSettings(
            descriptors,
            leftKeys,
            rightKeys,
            additionalRows: 1,
            addAdditionalRows: (grid, row) =>
            {
                var pupilGrid = new WrapPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(8, 0, 4, 0)
                };
                pupilGrid.Children.Add(new TextBlock
                {
                    Text = "子孔径数据 →",
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 14, 0)
                });
                AddPupilSetting("PupilSx", "Sx:");
                AddPupilSetting("PupilSy", "Sy:");
                AddPupilSetting("PupilSr", "Sr:");
                Grid.SetRow(pupilGrid, row);
                Grid.SetColumnSpan(pupilGrid, 5);
                grid.Children.Add(pupilGrid);

                void AddPupilSetting(string key, string labelText)
                {
                    var descriptor = byKey[key];
                    var label = new TextBlock
                    {
                        Text = labelText,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(4, 0)
                    };
                    var value = _settings.TryGetValue(key, out var saved)
                        ? saved
                        : descriptor.DefaultValue;
                    var control = CreateParameterControl(descriptor, value);
                    control.Margin = new Thickness(2, 0, 10, 0);
                    _parameterControls[key] = control;
                    WireSpotAutoApply(control);
                    pupilGrid.Children.Add(label);
                    pupilGrid.Children.Add(control);
                }
            });
    }

    private Control BuildReferenceStyleSettings(
        IReadOnlyList<AnalysisParameterDescriptor> descriptors,
        IReadOnlyList<string?> leftKeys,
        IReadOnlyList<string?> rightKeys,
        int additionalRows = 0,
        Action<Grid, int>? addAdditionalRows = null,
        bool stackColumnsWhenNarrow = false)
    {
        var byKey = descriptors.ToDictionary(descriptor => descriptor.Key);
        var settingRowCount = Math.Max(leftKeys.Count, rightKeys.Count);
        var rowCount = settingRowCount + Math.Max(0, additionalRows);
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,Auto,16,Auto,Auto"),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        for (var row = 0; row < rowCount; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
        }

        for (var row = 0; row < settingRowCount; row++)
        {
            if (row < leftKeys.Count && leftKeys[row] is { } leftKey)
            {
                AddSpotSetting(grid, byKey[leftKey], row, 0, 1);
            }

            if (row < rightKeys.Count && rightKeys[row] is { } rightKey)
            {
                AddSpotSetting(grid, byKey[rightKey], row, 3, 4);
            }
        }
        addAdditionalRows?.Invoke(grid, settingRowCount);
        Control fields = grid;
        if (stackColumnsWhenNarrow)
        {
            var columns = new[] { new Grid(), new Grid() };
            foreach (var column in columns)
            {
                column.ColumnDefinitions = new ColumnDefinitions(AnalysisKey == "Geometric Image Analysis" ? "150,*" : "*,Auto");
                for (var row = 0; row < settingRowCount; row++)
                    column.RowDefinitions.Add(AnalysisKey == "Geometric Image Analysis"
                        ? new RowDefinition(GridLength.Auto) { MinHeight = 34 } : new RowDefinition(34, GridUnitType.Pixel));
            }
            foreach (var child in grid.Children.ToArray())
            {
                var column = Grid.GetColumn(child);
                grid.Children.Remove(child);
                Grid.SetColumn(child, column < 3 ? column : column - 3);
                columns[column < 3 ? 0 : 1].Children.Add(child);
            }
            var breakpoint = AnalysisKey == "Physical Optics Propagation" ? 1000
                : AnalysisKey == "MTF" && UiLocalization.CurrentLanguage == UiLocalization.Chinese ? 418 : 530;
            fields = new ResponsiveSettingsGrid(columns, breakpoint);
        }

        var separator = new Border
        {
            Height = 1,
            Margin = new Thickness(4, 8),
            VerticalAlignment = VerticalAlignment.Center
        };
        separator.BindThemeResource(Border.BackgroundProperty, ThemeResourceBindings.Border);

        var applyButton = CreateSettingsFooterButton("应用");
        applyButton.Click += async (_, _) => await RunAsync();
        var okButton = CreateSettingsFooterButton("确定");
        okButton.Click += async (_, _) =>
        {
            await RunAsync();
            _settingsHost.IsVisible = false;
        };
        var cancelButton = CreateSettingsFooterButton("取消");
        cancelButton.Click += (_, _) =>
        {
            RebuildParameterPanel();
            _settingsHost.IsVisible = false;
        };
        var saveButton = CreateSettingsFooterButton("保存");
        saveButton.Click += async (_, _) => await SaveSettingsPresetAsync();
        var loadButton = CreateSettingsFooterButton("载入");
        loadButton.Click += async (_, _) => await LoadSettingsPresetAsync();
        var resetButton = CreateSettingsFooterButton("重置");
        resetButton.Click += async (_, _) =>
        {
            _settings = _analyses.MergeSettings(AnalysisName, null);
            RebuildParameterPanel();
            if (_parameterAutoApply.IsChecked == true)
            {
                await RunAsync();
            }
        };

        var footer = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                _parameterAutoApply,
                applyButton,
                okButton,
                cancelButton,
                saveButton,
                loadButton,
                resetButton
            }
        };
        if (AnalysisKey == "MTF")
            foreach (var button in new[] { applyButton, okButton, cancelButton, saveButton, loadButton, resetButton })
            {
                button.MinWidth = 48;
                button.Padding = new Thickness(6, 3);
            }
        _parameterAutoApply.Margin = new Thickness(3, 8, 8, 4);
        return new StackPanel
        {
            HorizontalAlignment = AnalysisKey is "Physical Optics Propagation" or "Geometric Image Analysis" ? HorizontalAlignment.Stretch : HorizontalAlignment.Left,
            Children = { fields, separator, footer }
        };
    }

    private void AddSpotSetting(
        Grid grid,
        AnalysisParameterDescriptor descriptor,
        int row,
        int labelColumn,
        int controlColumn)
    {
        var title = (AnalysisKey, descriptor.Key) switch
        {
            ("MTF", "MaximumFrequency") => "最大频率",
            ("MTF", "UsePolarization") => "使用偏振",
            _ => descriptor.DisplayName
        };
        var label = Label(title + "：");
        if (AnalysisKey == "Geometric Image Analysis") label.TextWrapping = TextWrapping.Wrap;
        label.Margin = new Thickness(8, 0, 8, 0);
        var value = _settings.TryGetValue(descriptor.Key, out var saved)
            ? saved
            : descriptor.DefaultValue;
        var control = CreateParameterControl(descriptor, value);
        if (AnalysisKey == "Physical Optics Propagation" && control is NumericUpDown) control.MinWidth = 120;
        if (title != descriptor.DisplayName)
        {
            AutomationProperties.SetName(control, title);
            AutomationProperties.SetHelpText(control, descriptor.DisplayName);
            ToolTip.SetTip(control, descriptor.DisplayName);
        }
        control.HorizontalAlignment = HorizontalAlignment.Stretch;
        control.Width = double.NaN;
        _parameterControls[descriptor.Key] = control;
        WireSpotAutoApply(control);

        Grid.SetRow(label, row);
        Grid.SetColumn(label, labelColumn);
        Grid.SetRow(control, row);
        Grid.SetColumn(control, controlColumn);
        grid.Children.Add(label);
        grid.Children.Add(control);
    }

    private void WireSpotAutoApply(Control control)
    {
        void Schedule()
        {
            if (_parameterAutoApply.IsChecked != true || _disposed)
            {
                return;
            }

            _operationStatus.MarkStale("设置已更改，正在自动刷新…");
            _automaticRefreshTimer.Stop();
            _automaticRefreshTimer.Start();
        }

        switch (control)
        {
            case NumericUpDown numeric:
                numeric.ValueChanged += (_, _) => Schedule();
                break;
            case ComboBox combo:
                combo.SelectionChanged += (_, _) => Schedule();
                break;
            case CheckBox check:
                check.IsCheckedChanged += (_, _) => Schedule();
                break;
            case FilePathInput file:
                file.Input.TextChanged += (_, _) => Schedule();
                break;
        }
    }

    private async Task SaveSettingsPresetAsync()
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null)
            {
                return;
            }

            var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = $"保存{AnalysisName}设置",
                SuggestedFileName = string.Equals(AnalysisKey, "Through Focus", StringComparison.Ordinal)
                    ? "through-focus-spot-settings.json"
                    : "spot-diagram-settings.json",
                DefaultExtension = "json",
                FileTypeChoices = new[]
                {
                    new FilePickerFileType("分析设置") { Patterns = new[] { "*.json" } }
                }
            });
            if (file is null)
            {
                return;
            }

            var settings = CaptureParameterSettings();
            var json = System.Text.Json.JsonSerializer.Serialize(
                settings,
                SettingsJsonOptions);
            await BoundedApplicationFile.WriteAllTextAtomicAsync(
                file.Path.LocalPath,
                json,
                BoundedApplicationFile.MaximumSettingsBytes,
                "Analysis settings");
            _operationStatus.MarkSynced($"{AnalysisName}设置已保存");
        }
        catch (Exception exception)
        {
            _operationStatus.MarkFailed($"保存设置失败：{exception.Message}");
        }
    }

    private async Task LoadSettingsPresetAsync()
    {
        try
        {
            var topLevel = TopLevel.GetTopLevel(this);
            if (topLevel is null)
            {
                return;
            }

            var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = $"载入{AnalysisName}设置",
                AllowMultiple = false,
                FileTypeFilter = new[]
                {
                    new FilePickerFileType("分析设置") { Patterns = new[] { "*.json" } }
                }
            });
            if (files.Count == 0)
            {
                return;
            }

            var json = await BoundedApplicationFile.ReadAllTextAsync(
                files[0].Path.LocalPath,
                BoundedApplicationFile.MaximumSettingsBytes,
                "Analysis settings");
            var saved = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(
                    json,
                    SettingsJsonOptions)
                ?? new Dictionary<string, string>();
            _settings = _analyses.MergeSettings(AnalysisName, saved);
            RebuildParameterPanel();
            if (_parameterAutoApply.IsChecked == true)
            {
                await RunAsync();
            }
            else
            {
                _operationStatus.MarkSynced($"{AnalysisName}设置已载入");
            }
        }
        catch (Exception exception)
        {
            _operationStatus.MarkFailed($"载入设置失败：{exception.Message}");
        }
    }

    internal Dictionary<string, string> CaptureParameterSettings()
    {
        var settings = new Dictionary<string, string>(_settings);
        foreach (var descriptor in _parameterDescriptors)
        {
            if (!_parameterControls.TryGetValue(descriptor.Key, out var control))
            {
                continue;
            }

            settings[descriptor.Key] = control switch
            {
                NumericUpDown numeric when numeric.Value.HasValue =>
                    numeric.Value.Value.ToString(CultureInfo.InvariantCulture),
                ComboBox combo when combo.SelectedItem is string selected => selected,
                ComboBox combo when combo.SelectedItem is ComboBoxItem { Tag: string selected } => selected,
                CheckBox check => (check.IsChecked == true).ToString(CultureInfo.InvariantCulture),
                FilePathInput file => file.Value,
                _ => settings[descriptor.Key]
            };
        }

        return settings;
    }

    private IReadOnlyDictionary<string, string>? SavedAnalysisSettings()
    {
        return _appSettings.AnalysisSettings.TryGetValue(AnalysisKey, out var settings)
            ? settings
            : null;
    }

    private string? SaveAnalysisSettings()
    {
        var hadPrevious = _appSettings.AnalysisSettings.TryGetValue(
            AnalysisKey,
            out var previous);
        try
        {
            if (_settings.Count == 0)
            {
                _appSettings.AnalysisSettings.Remove(AnalysisKey);
            }
            else
            {
                _appSettings.AnalysisSettings[AnalysisKey] = new Dictionary<string, string>(_settings);
            }

            if (_appSettings.TrySave(out var errorMessage))
            {
                return null;
            }

            RestorePrevious();
            return errorMessage ?? "无法写入应用设置。";
        }
        catch
        {
            RestorePrevious();
            throw;
        }

        void RestorePrevious()
        {
            if (hadPrevious)
            {
                _appSettings.AnalysisSettings[AnalysisKey] = previous!;
            }
            else
            {
                _appSettings.AnalysisSettings.Remove(AnalysisKey);
            }
        }
    }

    private Control CreateParameterControl(AnalysisParameterDescriptor descriptor, string value)
    {
        Control control = descriptor.Kind switch
        {
            AnalysisParameterKind.Choice => ChoiceInput(descriptor, value),
            AnalysisParameterKind.Text => new TextBox { Text = value, MinWidth = 120 },
            AnalysisParameterKind.File when descriptor.Key == "CoatingFile" =>
                new FilePathInput(value, SelectCoatingFileAsync, "镀膜实验室设计文件"),
            AnalysisParameterKind.Boolean => BooleanInput(value),
            AnalysisParameterKind.File when descriptor.Key == "OutputFile" =>
                new FilePathInput(value, SelectImageOutputFileAsync, "选择输出 PNG 或 BMP 无损图片"),
            AnalysisParameterKind.File => FileInput(value),
            _ => NumericInput(descriptor, value)
        };
        var automationTarget = control is FilePathInput file ? file.Input : control;
        AutomationProperties.SetName(automationTarget, descriptor.DisplayName);
        AutomationProperties.SetAutomationId(automationTarget, $"analysis-parameter-{descriptor.Key}");
        if (AnalysisKey == "Fourier MTF vs Field" && descriptor.Key.StartsWith("Frequency", StringComparison.Ordinal))
        {
            const string help = "设为 0 可停用该频率。六项均为 0 时显示零频曲线。";
            ToolTip.SetTip(control, help);
            AutomationProperties.SetHelpText(automationTarget, help);
        }
        if (descriptor.Key == "UseCheckedFocusedPupil")
        {
            const string help = "用于单波长、轴上、同轴系统的标量平面传播。固定像面网格，自动细化圆瞳积分并校验收敛。";
            ToolTip.SetTip(control, help);
            AutomationProperties.SetHelpText(automationTarget, help);
        }
        if (AnalysisKey == "Interferogram")
        {
            var help = descriptor.Key switch
            {
                "RefBeamToVertex" => "仅用于主光线靠近分析面顶点的小倾斜情况；条纹倍率必须为 1。",
                "Beam1" or "Beam2" => "参考光束的 OPD 为零；不同结构光束假定等强度且出瞳完全重叠，不补偿横移或放大率差异。",
                "XTilt" or "YTilt" => "全瞳直径上的附加条纹数，在 OPD 条纹倍率之后应用。",
                "ConsiderPathLengthDifference" => "使用两束光到各自像面的主光线总光程差改变整体条纹相位；参考光束光程为零。",
                "ContourFormat" => "留空自动选择；单个正数指定间隔，多个空格分隔的数指定等高线值（强度 0–1）。",
                _ => null
            };
            if (help is not null) { ToolTip.SetTip(control, help); AutomationProperties.SetHelpText(automationTarget, help); }
        }
        return control;
    }

    private static NumericUpDown NumericInput(AnalysisParameterDescriptor descriptor, string value)
    {
        var input = new NumericUpDown
        {
            Minimum = (decimal)descriptor.Minimum,
            Maximum = (decimal)descriptor.Maximum,
            Increment = (decimal)descriptor.Increment,
            Width = descriptor.Kind == AnalysisParameterKind.Double ? 108 : 92,
            ShowButtonSpinner = false
        };
        if (decimal.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            input.Value = Math.Clamp(parsed, input.Minimum, input.Maximum);
        }
        else if (decimal.TryParse(descriptor.DefaultValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var fallback))
        {
            input.Value = Math.Clamp(fallback, input.Minimum, input.Maximum);
        }

        return input;
    }

    private static ComboBox ChoiceInput(AnalysisParameterDescriptor descriptor, string value)
    {
        var choices = descriptor.Choices?.ToArray() ?? Array.Empty<string>();
        if (descriptor.ChoiceLabels is { } labels)
        {
            var labeledCombo = new ComboBox { MinWidth = 104 };
            var items = choices.Select(choice =>
            {
                var label = new TextBlock { Text = labels.GetValueOrDefault(choice, choice) };
                label.Bind(TextBlock.ForegroundProperty, labeledCombo.GetObservable(ComboBox.ForegroundProperty));
                UiLocalization.LocalizeChoiceLabel(label);
                return new ComboBoxItem { Tag = choice, Content = label };
            }).ToArray();
            labeledCombo.ItemsSource = items;
            labeledCombo.SelectedItem = items.FirstOrDefault(item => Equals(item.Tag, value))
                ?? items.First(item => Equals(item.Tag, descriptor.DefaultValue));
            return labeledCombo;
        }
        var combo = new ComboBox
        {
            ItemsSource = choices,
            SelectedItem = choices.Contains(value) ? value : descriptor.DefaultValue,
            MinWidth = 104
        };
        UiLocalization.BindChoices(combo);
        return combo;
    }

    private void RefreshConfigurationParameters()
    {
        var settings = CaptureParameterSettings();
        var descriptor = _analyses.GetParameters(AnalysisName)
            .FirstOrDefault(parameter => parameter.Key == AnalysisConfigurationSelection.Key);
        if (descriptor is null)
            settings.Remove(AnalysisConfigurationSelection.Key);
        else if (settings.TryGetValue(descriptor.Key, out var selection)
            && descriptor.Choices?.Contains(selection, StringComparer.Ordinal) != true)
            settings[descriptor.Key] = descriptor.DefaultValue;
        _settings = _analyses.MergeSettings(AnalysisName, settings);
        RebuildParameterPanel();
    }

    private static CheckBox BooleanInput(string value) => new()
    {
        IsChecked = bool.TryParse(value, out var flag) && flag,
        VerticalAlignment = VerticalAlignment.Center
    };
    private FilePathInput FileInput(string value) =>
        new(value, SelectImageFileAsync);

    private async Task<string?> SelectCoatingFileAsync()
    {
        if (TopLevel.GetTopLevel(this) is not { } window) return null;
        var files = await window.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = UiLocalization.Text("镀膜实验室设计文件"),
            FileTypeFilter = [new FilePickerFileType(UiLocalization.Text("镀膜实验室设计文件")) { Patterns = ["*.coating.json"] }]
        });
        var path = files.FirstOrDefault()?.TryGetLocalPath();
        if (path is null) return null;
        try
        {
            var scan = await Task.Run(() => CoatingDesign.Engine.DesignService.ReadSurfaceSettings(path));
            SetNumber("MinimumWavelengthNm", scan.Start);
            SetNumber("MaximumWavelengthNm", scan.End);
            SetNumber("IncidenceAngle", scan.Angle);
            SetNumber("FixedWavelengthNm", scan.Center);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException)
        {
            // Keep the selection so the analysis can display its file-specific diagnostic.
        }
        return path;

        void SetNumber(string key, double value)
        {
            if (_parameterControls.TryGetValue(key, out var control) && control is NumericUpDown number
                && value >= (double)number.Minimum && value <= (double)number.Maximum)
                number.Value = (decimal)value;
        }
    }

    private async Task<string?> SelectImageFileAsync()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
        {
            return null;
        }

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "\u9009\u62E9\u56FE\u50CF\u6A21\u62DF\u4F4D\u56FE",
            AllowMultiple = false,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("\u4F4D\u56FE")
                {
                    Patterns = new[] { "*.bmp", "*.png", "*.jpg", "*.jpeg", "*.ima" }
                }
            }
        });
        return files.Count == 0 ? null : files[0].Path.LocalPath;
    }

    private async Task<string?> SelectImageOutputFileAsync()
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null)
        {
            return null;
        }

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "选择图像模拟输出文件",
            SuggestedFileName = "image-simulation.png",
            DefaultExtension = "png",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("位图图像")
                {
                    Patterns = new[] { "*.png", "*.bmp" }
                }
            }
        });
        return file?.Path.LocalPath;
    }

    private sealed class FilePathInput : Grid
    {
        internal FilePathInput(
            string value,
            Func<Task<string?>> browse,
            string placeholder = "选择 BMP、PNG、JPEG 或 IMA 图像")
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto");
            Input = new TextBox
            {
                Text = value,
                MinWidth = 0,
                PlaceholderText = placeholder
            };
            var button = new Button
            {
                Content = "\u6D4F\u89C8\u2026",
                Margin = new Thickness(6, 0, 0, 0)
            };
            AutomationProperties.SetName(button, "浏览文件");
            button.Click += async (_, _) =>
            {
                var selected = await browse();
                if (!string.IsNullOrWhiteSpace(selected))
                {
                    Input.Text = selected;
                }
            };
            Children.Add(Input);
            Grid.SetColumn(button, 1);
            Children.Add(button);
        }

        internal TextBox Input { get; }

        internal string Value => Input.Text?.Trim() ?? string.Empty;
    }

}

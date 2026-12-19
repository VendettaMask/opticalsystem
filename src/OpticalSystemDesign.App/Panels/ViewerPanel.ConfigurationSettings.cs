using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Formatting;
using LensLengthUnit = OpticalSystemDesign.Application.Contracts.LensLengthUnitDto;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class ViewerPanel
{
    private readonly NumericUpDown _configurationOffsetX = SettingNumber(-1_000_000_000, 1_000_000_000, .1m, 0);
    private readonly NumericUpDown _configurationOffsetY = SettingNumber(-1_000_000_000, 1_000_000_000, .1m, 0);
    private readonly NumericUpDown _configurationOffsetZ = SettingNumber(-1_000_000_000, 1_000_000_000, .1m, 0);
    private readonly List<TextBlock> _configurationOffsetLabels = [];
    private LensLengthUnit? _configurationOffsetUnit;

    public event EventHandler? ParameterSettingsChanged;

    private IEnumerable<(Control Label, Control Editor)> ConfigurationSettingsFields()
    {
        if (!SupportsConfigurationRows) yield break;
        yield return Setting("结构排列", _configurationArrangementPicker);
        var inputs = new[] { _configurationOffsetX, _configurationOffsetY, _configurationOffsetZ };
        for (var i = 0; i < inputs.Length; i++)
        {
            inputs[i].Name = "ViewerConfigurationOffset" + "XYZ"[i];
            var field = Setting(new[] { "X 偏移 ({0})", "Y 偏移 ({0})", "Z 偏移 ({0})" }[i], inputs[i]);
            _configurationOffsetLabels.Add((TextBlock)field.Label);
            inputs[i].ValueChanged += (_, _) => ConfigurationDisplayChanged();
            yield return field;
        }
        UpdateConfigurationOffsetLabels();
    }

    private void UpdateConfigurationOffsetLabels()
    {
        for (var i = 0; i < _configurationOffsetLabels.Count; i++)
        {
            _configurationOffsetLabels[i].Text = UiLocalization.Format(
                new[] { "X 偏移 ({0})", "Y 偏移 ({0})", "Z 偏移 ({0})" }[i],
                (_configurationOffsetUnit ?? LensLengthUnit.Millimeter).Symbol());
            AutomationProperties.SetName(new[] { _configurationOffsetX, _configurationOffsetY, _configurationOffsetZ }[i],
                _configurationOffsetLabels[i].Text);
        }
    }

    private void UpdateConfigurationOffsetUnit(LensLengthUnit unit)
    {
        if (_configurationOffsetUnit is { } previous && previous != unit)
        {
            var factor = (decimal)previous.Millimeters() / (decimal)unit.Millimeters();
            foreach (var input in new[] { _configurationOffsetX, _configurationOffsetY, _configurationOffsetZ })
                input.Value *= factor;
        }
        _configurationOffsetUnit = unit;
        UpdateConfigurationOffsetLabels();
    }

    private void RestoreConfigurationDisplaySettings(IReadOnlyDictionary<string, string> settings)
    {
        var options = _visualization.GetVisualizationOptions();
        var choice = settings.GetValueOrDefault("Configuration");
        _configurationIndex = choice == "All" && options.ConfigurationCount > 1 ? -1
            : int.TryParse(choice, out var number) && number > 0 && number <= options.ConfigurationCount ? number - 1 : null;
        RefreshSelectorOptions(preserveSelection: true);
        _configurationArrangementPicker.SelectedIndex = settings.GetValueOrDefault("ConfigurationArrangement") == "Rows" ? 1 : 0;
        var savedUnit = Enum.TryParse<LensLengthUnit>(settings.GetValueOrDefault("ConfigurationOffsetUnit"), out var parsed)
            && Enum.IsDefined(parsed) ? parsed : _configurationOffsetUnit ?? options.LensLengthUnit;
        var factor = (decimal)savedUnit.Millimeters() / (decimal)options.LensLengthUnit.Millimeters();
        var inputs = new[] { _configurationOffsetX, _configurationOffsetY, _configurationOffsetZ };
        for (var i = 0; i < inputs.Length; i++)
            if (decimal.TryParse(settings.GetValueOrDefault("ConfigurationOffset" + "XYZ"[i]),
                NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) inputs[i].Value = value * factor;
    }

    private void ApplyConfigurationDisplaySettings()
    {
        var enabled = SupportsConfigurationRows && !IsNonSequential3D() && _configurationIndex == -1;
        _configurationArrangementPicker.IsEnabled = enabled;
        var rows = SupportsConfigurationRows && _configurationArrangementPicker.SelectedIndex == 1;
        _scene.ConfigurationArrangement = rows ? OpticSceneConfigurationArrangement.Rows : OpticSceneConfigurationArrangement.Overlay;
        var factor = (_configurationOffsetUnit ?? LensLengthUnit.Millimeter).Millimeters();
        _scene.ConfigurationOffsetMillimeters = enabled && !rows
            ? new((double)(_configurationOffsetX.Value ?? 0) * factor,
                (double)(_configurationOffsetY.Value ?? 0) * factor, (double)(_configurationOffsetZ.Value ?? 0) * factor)
            : new(0, 0, 0);
        foreach (var input in new[] { _configurationOffsetX, _configurationOffsetY, _configurationOffsetZ })
            input.IsEnabled = enabled && !rows;
    }

    private void ConfigurationDisplayChanged()
    {
        if (_updatingSettings || _disposed) return;
        ApplyConfigurationDisplaySettings();
        ParameterSettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public Dictionary<string, string> CaptureParameterSettings()
    {
        static string Number(decimal? value) => (value ?? 0).ToString(CultureInfo.InvariantCulture);
        var result = new Dictionary<string, string>
        {
            ["ViewerSettingsVersion"] = "1",
            ["Configuration"] = _configurationIndex == -1 ? "All" : _configurationIndex.HasValue
                ? (_configurationIndex.Value + 1).ToString(CultureInfo.InvariantCulture) : "Current",
            ["ConfigurationArrangement"] = _configurationArrangementPicker.SelectedIndex == 1 ? "Rows" : "Overlay",
            ["ConfigurationOffsetX"] = Number(_configurationOffsetX.Value),
            ["ConfigurationOffsetY"] = Number(_configurationOffsetY.Value),
            ["ConfigurationOffsetZ"] = Number(_configurationOffsetZ.Value),
            ["ConfigurationOffsetUnit"] = (_configurationOffsetUnit ?? LensLengthUnit.Millimeter).ToString(),
            ["FieldNumber"] = ((SelectedValue(_fieldPicker) ?? -1) + 1).ToString(CultureInfo.InvariantCulture),
            ["WavelengthNumber"] = ((SelectedValue(_wavelengthPicker) ?? -1) + 1).ToString(CultureInfo.InvariantCulture),
            ["RayCount"] = Number(_rayCount.Value),
            ["RayPattern"] = ((OpticalSystemDesign.Application.Contracts.LayoutRayPatternDto)_rayPatternPicker.SelectedIndex).ToString(),
            ["ColorMode"] = _colorModePicker.SelectedIndex switch { 1 => "Wavelength", 2 => "Configuration", 3 => "WaveNumber", _ => "Field" },
            ["DeleteVignetted"] = (_deleteVignetted.IsChecked == true).ToString(),
            ["YStretch"] = Number(_yStretch.Value),
            ["UpperPupil"] = Number(_upperPupil.Value),
            ["LowerPupil"] = Number(_lowerPupil.Value),
            ["ScaleBar"] = (_scalePicker.SelectedIndex != 1).ToString(),
            ["LineWidth"] = _lineWidthPicker.SelectedIndex.ToString(CultureInfo.InvariantCulture),
            ["SuppressFrame"] = (_suppressFrame.IsChecked == true).ToString(),
            ["RayArrows"] = (_rayArrows.IsChecked == true).ToString(),
            ["MarginalAndChiefOnly"] = (_marginalAndChiefOnly.IsChecked == true).ToString()
        };
        if (SelectedValue(_startSurfacePicker) is { } first) result["FirstSurface"] = first.ToString(CultureInfo.InvariantCulture);
        if (SelectedValue(_endSurfacePicker) is { } last) result["LastSurface"] = last.ToString(CultureInfo.InvariantCulture);
        if (_scene.ActiveViewPreset is { } preset) result["ViewPreset"] = preset.ToString();
        return result;
    }
}

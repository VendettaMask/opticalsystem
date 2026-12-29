using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.App.Panels;

internal sealed class PrismFaceEditor
{
    private sealed record Option(PrismFaceId Id, string Label)
    {
        public override string ToString() => Label;
    }

    private sealed record Setting(MeshFacetInteraction Interaction, string Percent, double? Original = null);
    private readonly Dictionary<(int Group, PrismFaceId Face), Setting> _settings = [];
    public ComboBox Selection { get; } = new() { Name = "nsc-prism-face", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _materialFace = new() { Name = "nsc-prism-material-face", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly ComboBox _behavior = new() { Name = "nsc-prism-interaction", HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _transmission = new() { Name = "nsc-prism-transmission" };
    private readonly bool _polarized;
    private int _group;
    private bool _sync;
    private Option[] _items = [];
    public PrismFaceId Current => (Selection.SelectedItem as Option)?.Id ?? default;
    public event Action? Changed;

    public PrismFaceEditor(NonSequentialPrism initial, NonSequentialMeshCoatings? coatings)
    {
        _polarized = coatings?.RequiresPolarizedTracing ?? false;
        var group = initial.Corners is null ? 0 : 1;
        for (int n = 1; n <= 6; n++)
        {
            var t = coatings?.Faces.FirstOrDefault(f => f.FaceNumber == n)?.Transmittance;
            _settings[(group, new(0, n))] = new(initial.Interactions[n],
                t.HasValue ? (100 * t.Value).ToString("G15", CultureInfo.InvariantCulture) : "", t);
        }
        Selection.SelectionChanged += (_, _) =>
        {
            if (_sync) return;
            ShowSelection();
            Changed?.Invoke();
        };
    }

    public Control CreateMaterialFields()
    {
        var layout = new StackPanel
        {
            Tag = "material", Spacing = 8,
            Children = { Field("当前光学面", _materialFace), Field("面属性", _behavior), Field("理想透射率 (%)", _transmission) }
        };
        _materialFace.ItemsSource = _items;
        _materialFace.SelectionChanged += (_, _) =>
        {
            if (!_sync && _materialFace.SelectedItem is Option selected) Select(selected.Id);
        };
        UiLocalization.BindLanguage(layout, () =>
        {
            _sync = true;
            _behavior.ItemsSource = new[] { UiLocalization.Text("继承对象"), UiLocalization.Text("理想反射"), UiLocalization.Text("吸收") };
            _transmission.PlaceholderText = UiLocalization.Text("未指定");
            ToolTip.SetTip(_transmission, UiLocalization.Text("留空使用材料界面，指定值须大于 0 且小于 100。"));
            _sync = false;
            ShowSelection();
        });
        _behavior.SelectionChanged += (_, _) =>
        {
            if (_sync || _behavior.SelectedIndex < 0) return;
            var interaction = (MeshFacetInteraction)_behavior.SelectedIndex;
            _settings[(_group, Current)] = Lookup(Current) with { Interaction = interaction };
            ShowSelection();
            Changed?.Invoke();
        };
        _transmission.PropertyChanged += (_, e) =>
        {
            if (_sync || e.Property != TextBox.TextProperty) return;
            _settings[(_group, Current)] = Lookup(Current) with { Percent = _transmission.Text ?? "", Original = null };
            Changed?.Invoke();
        };
        return layout;
    }

    private static Control Field(string title, Control control)
    {
        var label = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        UiLocalization.BindLanguage(label, () =>
        {
            label.Text = UiLocalization.Text(title);
            AutomationProperties.SetName(control, label.Text);
        });
        return new StackPanel { Spacing = 4, Children = { label, control } };
    }

    private Setting Lookup(PrismFaceId face) => _settings.GetValueOrDefault((_group, face)) ?? new(MeshFacetInteraction.Inherit, "");

    public void Select(PrismFaceId id)
    {
        if (_items.FirstOrDefault(f => f.Id == id) is { } match) Selection.SelectedItem = match;
    }

    private void ShowSelection()
    {
        if (Selection.SelectedItem is not Option) return;
        _sync = true;
        _materialFace.SelectedItem = Selection.SelectedItem;
        var face = Lookup(Current);
        _behavior.SelectedIndex = (int)face.Interaction;
        _transmission.IsEnabled = face.Interaction == MeshFacetInteraction.Inherit;
        _transmission.Text = _transmission.IsEnabled ? face.Percent : "";
        _sync = false;
    }

    public void Configure(PrismPlacement[] parts)
    {
        int group = parts.Length == 2 ? 2 : parts[0].Design.Corners is null ? 0 : 1;
        var options = new List<Option>();
        for (int i = 0; i < parts.Length; i++)
        {
            var d = parts[i].Design;
            string[] names = d.Corners is not null
                ? ["AB", "BC", "CD", "DA", "−Y", "+Y"] : ["底面", "右侧面", "左侧面", "−Y", "+Y", "顶面"];
            var count = d.Corners is null && d.TopWidth == 0 ? 5 : 6;
            for (int n = 1; n <= count; n++)
            {
                var prefix = group == 2 ? (i == 0 ? "A · " : "B · ") : "";
                options.Add(new(new(i, n), prefix + UiLocalization.Format("面 {0}", n) + "  " + UiLocalization.Text(names[n - 1])));
            }
        }
        if (group == _group && _items.SequenceEqual(options)) return;
        var id = group == _group && Current.Number != 0 ? Current : new PrismFaceId(0, group == 0 ? 2 : 3);
        _group = group;
        _sync = true;
        Selection.ItemsSource = _materialFace.ItemsSource = _items = options.ToArray();
        Selection.SelectedItem = _items.FirstOrDefault(f => f.Id == id) ?? _items[0];
        _sync = false;
        ShowSelection();
    }

    public PrismInteractions Interactions => PrismInteractions.From(n => n <= _items.Length ? Lookup(new(0, n)).Interaction : MeshFacetInteraction.Inherit);

    public NonSequentialMeshCoatings? ReadCoatings()
    {
        var coatings = new List<NonSequentialIdealFaceCoating>();
        foreach (var option in _items)
        {
            var edit = Lookup(option.Id);
            if (edit.Interaction != MeshFacetInteraction.Inherit || string.IsNullOrWhiteSpace(edit.Percent)) continue;
            if (!double.TryParse(edit.Percent, NumberStyles.Float, CultureInfo.InvariantCulture, out var t) || !(t > 0 && t < 100))
                throw new InvalidDataException(UiLocalization.Format("{0} 的透射率须大于 0 且小于 100，或留空。", option.Label));
            coatings.Add(new(option.Id.Number, edit.Original ?? t / 100));
        }
        return coatings.Count == 0 ? null : new(coatings, _polarized);
    }

    public void Flip(int first, int second)
    {
        PrismFaceId a = new(0, first), b = new(0, second);
        (_settings[(_group, a)], _settings[(_group, b)]) = (Lookup(b), Lookup(a));
        _sync = true;
        Select(Current == a ? b : Current == b ? a : Current);
        _sync = false;
        ShowSelection();
    }
}

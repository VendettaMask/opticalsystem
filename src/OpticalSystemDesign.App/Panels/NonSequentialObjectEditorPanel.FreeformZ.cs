using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class NonSequentialObjectEditorPanel
{
    private void FreeformZFields(FreeformZParameters profile)
    {
        Field("solid", "封闭实体", profile.Solid);
        Field("behavior", "交互", profile.Behavior);
        Field("material", "材料", profile.Material);
        var grid = new Grid { ColumnDefinitions = new("0.65*,*,*"), ColumnSpacing = 6, RowSpacing = 5 };
        void Cell(int row, int column, Control control)
        {
            if (grid.RowDefinitions.Count <= row) grid.RowDefinitions.Add(new(GridLength.Auto));
            Grid.SetRow(control, row);
            Grid.SetColumn(control, column);
            grid.Children.Add(control);
        }
        void Heading(int column, string label)
        {
            var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
            UiLocalization.BindLanguage(text, () => text.Text = UiLocalization.Text(label));
            Cell(0, column, text);
        }
        void Coordinate(int row, int column, string field, string label, double value)
        {
            var key = field + row.ToString(CultureInfo.InvariantCulture);
            var box = new TextBox
            {
                Name = "nsc-field-" + key,
                MinWidth = 0,
                IsReadOnly = row == 1 && column == 1,
                Text = value.ToString("R", CultureInfo.InvariantCulture)
            };
            box.Classes.Add("numeric-text");
            UiLocalization.BindLanguage(box, () => AutomationProperties.SetName(box,
                UiLocalization.Format("控制点 {0} · {1}", row, UiLocalization.Text(label))));
            _fields[key] = box;
            Cell(row, column, box);
        }
        Heading(0, "控制点");
        Heading(1, "Z (mm)");
        Heading(2, "半径 (mm)");
        for (int i = 0; i < profile.Points.Count; i++)
        {
            var point = profile.Points[i];
            Cell(i + 1, 0, new TextBlock
            {
                Text = (i + 1).ToString(CultureInfo.InvariantCulture),
                VerticalAlignment = VerticalAlignment.Center
            });
            Coordinate(i + 1, 1, "freeformZ", "Z (mm)", point.Z);
            Coordinate(i + 1, 2, "freeformRadius", "半径 (mm)", point.Radius);
        }
        _parameters.Children.Add(grid);
    }

    private FreeformZParameters ReadFreeformZ(int count) => new(
        Enumerable.Range(1, count).Select(i => new FreeformZPoint(D("freeformZ" + i), D("freeformRadius" + i))).ToArray(),
        B("solid"), S("material"), E<NonSequentialSurfaceBehavior>("behavior"));

    private void HexagonalArrayFields(HexagonalSourceArray? array)
    {
        Field("hexArray", "六角阵列", array is not null);
        Field("hexRings", "阵列环数", array?.Rings ?? 1, "中心单元为第一环，功率与射线数均按单元设置。");
        var rings = _parameters.Children[^1];
        Field("hexPitch", "阵列间距 (mm)", array?.PitchMillimeters ?? 1);
        var pitch = _parameters.Children[^1];
        var enabled = (CheckBox)_fields["hexArray"];
        void UpdateVisibility() => rings.IsVisible = pitch.IsVisible = enabled.IsChecked == true;
        enabled.IsCheckedChanged += (_, _) => UpdateVisibility();
        UpdateVisibility();
    }
}

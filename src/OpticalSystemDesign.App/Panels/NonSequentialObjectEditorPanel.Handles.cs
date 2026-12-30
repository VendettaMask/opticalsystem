using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using OpticalSystemDesign.App.Controls;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.App.Panels;

public sealed partial class NonSequentialObjectEditorPanel
{
    private readonly ToggleButton _moveTool = new() { ContentTemplate = LocalIconLabel.Template("move"), Name = "nsc-handle-move" };
    private readonly ToggleButton _rotateTool = new() { ContentTemplate = LocalIconLabel.Template("action-reset-view"), Name = "nsc-handle-rotate" };
    private readonly CheckBox _localAxes = new() { Name = "nsc-handle-local", Margin = new Thickness(6, 0) };
    private Guid? _handleAnchor;

    private void ConfigureHandleTools(ToggleButton pan)
    {
        void Tool(ToggleButton button, string text, string help)
        {
            button.Padding = new Thickness(8, 4);
            UiLocalization.BindLanguage(button, () =>
            {
                button.Content = UiLocalization.Text(text);
                AutomationProperties.SetName(button, UiLocalization.Text(text));
                AutomationProperties.SetHelpText(button, UiLocalization.Text(help));
                ToolTip.SetTip(button, UiLocalization.Text(help));
            });
        }
        Tool(_moveTool, "移动", "拖动选中对象在视图平面内移动，拖动箭头沿轴移动。拖动空白处平移视图。按 Esc 取消。");
        Tool(_rotateTool, "旋转", "拖动选中对象自由旋转，拖动圆环绕轴旋转。拖动空白处旋转视图。按 Esc 取消。");
        Tool(_localAxes, "局部轴", "使用基准对象的局部坐标轴，关闭时使用全局坐标轴。");
        foreach (var tool in new[] { pan, _moveTool, _rotateTool })
        {
            tool.IsCheckedChanged += (_, _) =>
            {
                if (tool.IsChecked == true)
                    foreach (var other in new[] { pan, _moveTool, _rotateTool })
                        if (other != tool && other.IsChecked == true) other.IsChecked = false;
                _model.PanWithLeftButton = pan.IsChecked == true || _moveTool.IsChecked == true;
                UpdateObjectHandles();
            };
        }
        _localAxes.IsCheckedChanged += (_, _) => UpdateObjectHandles();
    }

    private void UpdateObjectHandles()
    {
        bool rotate = _rotateTool.IsChecked == true;
        _localAxes.IsEnabled = rotate || _moveTool.IsChecked == true;
        if (!_localAxes.IsEnabled || !_model.IsVisible || _document is null || _fullScene is null ||
            _fullScene.SourceRevision != _events.Revision || _selectedIds.Count == 0)
        {
            _model.SetHandles(null);
            return;
        }
        var rows = _document.Objects;
        var anchor = rows.Where(r => _selectedIds.Contains(r.Id) && r.Visible && (_isolatedIds is null || _isolatedIds.Contains(r.Id)))
            .OrderByDescending(r => r.Id == _handleAnchor).FirstOrDefault();
        if (anchor is null) { _model.SetHandles(null); return; }
        var ids = _selectedIds.Prepend(anchor.Id).Distinct().ToArray();
        // A referenced child follows its parent even if it is not explicitly selected.
        var descendants = rows.Where(r => r.ReferenceObjectId.HasValue).ToLookup(r => r.ReferenceObjectId!.Value);
        var moving = ids.ToHashSet();
        var queue = new Queue<Guid>(ids);
        while (queue.TryDequeue(out var id))
            foreach (var child in descendants[id])
                if (moving.Add(child.Id)) queue.Enqueue(child.Id);
        var numbers = rows.Where(r => moving.Contains(r.Id)).Select(r => r.ObjectNumber).ToHashSet();
        var revision = _events.Revision;
        var basis = _localAxes.IsChecked == true ? _service.GetWorldBasis(anchor.Id) : Matrix3x3.Identity;
        _model.SetHandles(new(_service.GetWorldOrigin(anchor.Id), basis, numbers, rotate, Commit));

        long? Commit(NonSequentialTransform transform)
        {
            if (_disposed || _events.Revision != revision || !_selectedIds.SetEquals(ids)) return null;
            try
            {
                _service.TransformObjects(ids, transform);
                return _poseEditRevision = _events.Revision;
            }
            catch (Exception error)
            {
                _summary.Text = UiLocalization.Text(error.Message);
                return null;
            }
        }
    }
}

using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using OpticalSystemDesign.App.Services;

namespace OpticalSystemDesign.App.Controls;

/// <summary>Keep the native tabs, access keys and scroll viewers when the ribbon overflows.</summary>
internal sealed class RibbonNavigation
{
    private const double ArrowWidth = 28;
    private readonly TabControl _tabs;
    private readonly Button _previous = Arrow("RibbonPrevious", "action-previous", "向左滚动");
    private readonly Button _next = Arrow("RibbonNext", "action-next", "向右滚动");
    private ScrollViewer? _page;
    private readonly DispatcherTimer _motion = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private long _started;
    private double _from, _target;
    private IPointer? _pointer;
    private Point _press;
    private double _pressOffset;
    private bool _dragging;

    internal RibbonNavigation(TabControl tabs, Panel layer)
    {
        _tabs = tabs;
        var menu = new MenuFlyout();
        var more = new DropDownButton
        {
            Name = "RibbonMoreTabs",
            Content = "更多",
            ContentTemplate = LocalIconLabel.Template("action-more"),
            Flyout = menu,
            IsVisible = false,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Padding = new Thickness(6, 1),
            MinHeight = 0
        };
        AutomationProperties.SetName(more, "更多");
        HeaderStrip? strip = null;
        tabs.ItemsPanel = new FuncTemplate<Panel?>(() => strip = new HeaderStrip(more));
        // The flyout presenter takes its items before Opening. Keep the native items
        // alive and update their state when the current layout is known.
        foreach (var tab in tabs.Items.OfType<TabItem>())
        {
            var icon = (tab.Content as Control)?.GetLogicalDescendants().OfType<LocalIcon>().FirstOrDefault();
            var item = new MenuItem { Icon = DropDownIcons.Create(icon?.IconName ?? "action-more") };
            menu.Opening += (_, _) =>
            {
                item.Header = UiLocalization.Text(AutomationProperties.GetName(tab) ?? "");
                item.IsVisible = tab.IsVisible && tab.Bounds.Width == 0;
                item.IsEnabled = tab.IsEnabled;
            };
            item.Click += (_, _) =>
            {
                tabs.SelectedItem = tab;
                Dispatcher.UIThread.Post(() =>
                {
                    if (tab.IsSelected) tab.Focus();
                }, DispatcherPriority.Loaded);
            };
            menu.Items.Add(item);
        }
        layer.Children.Add(more);
        layer.Children.Add(_previous);
        layer.Children.Add(_next);
        _previous.HorizontalAlignment = HorizontalAlignment.Left;
        _next.HorizontalAlignment = HorizontalAlignment.Right;
        _previous.Click += (_, _) => Move(false);
        _next.Click += (_, _) => Move(true);
        _motion.Tick += Animate;
        tabs.SelectionChanged += (_, args) =>
        {
            if (args.Source != tabs) return;
            strip?.InvalidateArrange();
            SelectPage();
        };
        tabs.AttachedToVisualTree += (_, _) => SelectPage();
        tabs.DetachedFromVisualTree += (_, _) => StopInteraction();
        SelectPage();
    }

    private static Button Arrow(string name, string icon, string label)
    {
        var button = new RepeatButton
        {
            Name = name,
            Content = DropDownIcons.Create(icon),
            Delay = 380,
            Interval = 180,
            ClickMode = ClickMode.Press,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Bottom,
            Width = ArrowWidth - 4,
            MinWidth = 0,
            Padding = new Thickness(0),
            Margin = new Thickness(2, 0, 2, 6),
            IsVisible = false
        };
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        return button;
    }

    private void SelectPage()
    {
        var page = (_tabs.SelectedItem as TabItem)?.Content as ScrollViewer;
        if (page == _page) return;
        if (_page is not null)
        {
            StopInteraction();
            _page.ScrollChanged -= OnScrollChanged;
            _page.SizeChanged -= OnSizeChanged;
            _page.RemoveHandler(InputElement.PointerPressedEvent, OnPressed);
            _page.RemoveHandler(InputElement.PointerMovedEvent, OnMoved);
            _page.RemoveHandler(InputElement.PointerReleasedEvent, OnReleased);
            _page.RemoveHandler(InputElement.PointerWheelChangedEvent, OnWheel);
            _page.PointerCaptureLost -= OnCaptureLost;
        }
        _page = page;
        if (page is not null)
        {
            page.ScrollChanged += OnScrollChanged;
            page.SizeChanged += OnSizeChanged;
            page.IsScrollInertiaEnabled = false;
            page.AddHandler(InputElement.PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
            page.AddHandler(InputElement.PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
            page.AddHandler(InputElement.PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
            page.AddHandler(InputElement.PointerWheelChangedEvent, OnWheel, RoutingStrategies.Tunnel);
            page.PointerCaptureLost += OnCaptureLost;
        }
        UpdateArrows();
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs args)
    {
        StopInteraction();
        UpdateArrows();
    }
    private void OnScrollChanged(object? sender, ScrollChangedEventArgs args) => UpdateArrows();

    private void UpdateArrows()
    {
        var page = _page;
        if (page is null)
        {
            _previous.IsVisible = _next.IsVisible = false;
            return;
        }
        var overflow = page.Viewport.Width > 0 &&
            page.Extent.Width > page.Viewport.Width + page.Margin.Left + page.Margin.Right + .5;
        // Keep the same origin as a fitting page. The back arrow overlays the scrolled
        // edge so its appearance never shifts the commands under a dragging pointer.
        page.Margin = new Thickness(0, 0, overflow ? ArrowWidth : 0, 0);
        var left = overflow && page.Offset.X > .5;
        var right = overflow && page.Offset.X + page.Viewport.Width < page.Extent.Width - .5;
        if (left != _previous.IsVisible || right != _next.IsVisible || overflow != (page.OpacityMask is not null))
            page.OpacityMask = overflow ? EdgeFade(left, right) : null;
        _previous.IsVisible = left;
        _next.IsVisible = right;
        if (!overflow) return;
        _previous.Height = _next.Height = Math.Max(20, page.Bounds.Height - 12);
    }

    private static LinearGradientBrush EdgeFade(bool left, bool right) => new()
    {
        StartPoint = left ? new RelativePoint(ArrowWidth, 0, RelativeUnit.Absolute) : RelativePoint.TopLeft,
        EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
        GradientStops =
        {
            new GradientStop(left ? Colors.Transparent : Colors.Black, 0),
            new GradientStop(Colors.Black, .02),
            new GradientStop(Colors.Black, .98),
            new GradientStop(right ? Colors.Transparent : Colors.Black, 1)
        }
    };

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_page is not { } page || !_previous.IsVisible && !_next.IsVisible ||
            e.GetCurrentPoint(page).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed) return;
        if (_pointer is not null && _pointer != e.Pointer) return;
        _motion.Stop();
        _pointer = e.Pointer;
        _dragging = false;
        _press = e.GetPosition(page);
        _pressOffset = page.Offset.X;
        // Opacity masks do not participate in hit testing. Treat the masked area
        // around the back arrow as drag space, even if there is a command under it.
        if (_previous.IsVisible && _press.X < ArrowWidth)
        {
            e.Handled = true;
            e.Pointer.Capture(page);
        }
        else if (e.Source is not Button && (e.Source as Visual)?.FindAncestorOfType<Button>() is null)
            e.Pointer.Capture(page);
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        if (_page is not { } page || e.Pointer != _pointer) return;
        if (!e.GetCurrentPoint(page).Properties.IsLeftButtonPressed) { EndDrag(); return; }
        var delta = e.GetPosition(page) - _press;
        if (!_dragging)
        {
            if (Math.Abs(delta.X) < 6 || Math.Abs(delta.X) < Math.Abs(delta.Y)) return;
            // Let a normal press reach the button. Take its capture only once this is a drag.
            _dragging = true;
            e.Pointer.Capture(page);
        }
        e.Handled = true;
        ScrollTo(page, _pressOffset - delta.X);
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (e.Pointer != _pointer || e.InitialPressMouseButton != MouseButton.Left) return;
        if (_dragging) e.Handled = true;
        EndDrag();
    }

    private void OnCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        if (e.Pointer == _pointer && e.Source == _page) EndDrag();
    }

    private void EndDrag()
    {
        var pointer = _pointer;
        _pointer = null;
        _dragging = false;
        if (pointer is not null && pointer.Captured == _page) pointer.Capture(null);
    }

    private void StopInteraction()
    {
        _motion.Stop();
        EndDrag();
    }

    private void OnWheel(object? sender, PointerWheelEventArgs e)
    {
        if (_page is not { } page || _dragging || e.KeyModifiers.HasFlag(KeyModifiers.Control)
            || !_previous.IsVisible && !_next.IsVisible) return;
        var delta = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) ? e.Delta.X : e.Delta.Y;
        _motion.Stop();
        var before = page.Offset.X;
        ScrollTo(page, before - delta * 72);
        e.Handled = page.Offset.X != before;
    }

    private void Move(bool forward)
    {
        if (_page is not { Content: StackPanel content } page || _dragging) return;
        var left = _motion.IsEnabled ? _target : page.Offset.X;
        var width = page.Viewport.Width;
        var limit = Math.Max(0, page.Extent.Width - width);
        var target = forward ? limit : 0;
        // Measure actual translated command widths. A step exposes the nearest hidden command.
        foreach (var button in content.GetLogicalDescendants().OfType<Button>())
        {
            if (!button.IsEffectivelyVisible || !button.Classes.Contains("ribbon-command") ||
                button.TranslatePoint(default, content) is not { } point) continue;
            var start = point.X + content.Margin.Left;
            var end = start + button.Bounds.Width;
            if (forward && end > left + width + .5) target = Math.Min(target, end - width + content.Margin.Right);
            if (!forward && start < left + ArrowWidth - .5)
                target = Math.Max(target, start - ArrowWidth - content.Margin.Left);
        }
        _from = page.Offset.X;
        _target = target;
        _started = Stopwatch.GetTimestamp();
        _motion.Start();
    }

    private void Animate(object? sender, EventArgs args)
    {
        if (_page is not { } page) { _motion.Stop(); return; }
        var t = Math.Min(1, Stopwatch.GetElapsedTime(_started).TotalMilliseconds / 145);
        ScrollTo(page, _target + (_from - _target) * Math.Pow(1 - t, 3));
        if (t >= 1) _motion.Stop();
    }

    private static void ScrollTo(ScrollViewer page, double x) =>
        page.Offset = new Vector(Math.Clamp(x, 0, Math.Max(0, page.Extent.Width - page.Viewport.Width)), 0);

    private sealed class HeaderStrip(DropDownButton more) : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            double width = 0, height = 0;
            foreach (var tab in Children)
            {
                tab.Measure(Size.Infinity);
                width += tab.DesiredSize.Width;
                height = Math.Max(height, tab.DesiredSize.Height);
            }
            more.IsVisible = width > availableSize.Width;
            if (more.IsVisible)
            {
                more.Height = height;
                more.Measure(availableSize);
            }
            return new Size(Math.Min(width, availableSize.Width), height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var selected = Children.OfType<TabItem>().FirstOrDefault(tab => tab.IsSelected);
            var remaining = finalSize.Width - (more.IsVisible ? more.DesiredSize.Width : 0);
            var reserved = selected?.DesiredSize.Width ?? 0;
            double x = 0;
            var full = false;
            foreach (var tab in Children)
            {
                if (tab == selected) reserved = 0;
                var width = tab.DesiredSize.Width;
                if (tab != selected && (full || width + reserved > remaining + .5))
                {
                    full = true;
                    tab.Arrange(default);
                    continue;
                }
                tab.Arrange(new Rect(x, 0, width, finalSize.Height));
                x += width;
                remaining -= width;
            }
            return finalSize;
        }
    }
}

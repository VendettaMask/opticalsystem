using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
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
        tabs.SelectionChanged += (_, args) =>
        {
            if (args.Source != tabs) return;
            strip?.InvalidateArrange();
            SelectPage();
        };
        tabs.AttachedToVisualTree += (_, _) => SelectPage();
        SelectPage();
    }

    private static Button Arrow(string name, string icon, string label)
    {
        var button = new Button
        {
            Name = name,
            Content = DropDownIcons.Create(icon),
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
            _page.ScrollChanged -= OnScrollChanged;
            _page.SizeChanged -= OnSizeChanged;
        }
        _page = page;
        if (page is not null)
        {
            page.ScrollChanged += OnScrollChanged;
            page.SizeChanged += OnSizeChanged;
        }
        UpdateArrows();
    }

    private void OnSizeChanged(object? sender, SizeChangedEventArgs args) => UpdateArrows();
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
        _previous.IsVisible = overflow && page.Offset.X > .5;
        _next.IsVisible = overflow && page.Offset.X + page.Viewport.Width < page.Extent.Width - .5;
        page.Margin = new Thickness(_previous.IsVisible ? ArrowWidth : 0, 0, _next.IsVisible ? ArrowWidth : 0, 0);
        if (page.Content is not StackPanel content) return;
        if (!overflow)
        {
            content.Clip = null;
            return;
        }
        _previous.Height = _next.Height = Math.Max(20, page.Bounds.Height - 12);

        // A truncated label should never look like a complete, different command.
        var left = 0d;
        var right = page.Viewport.Width;
        foreach (var command in Commands(page))
        {
            if (command.Left < -.5 && command.Right > 0) left = command.Right;
            if (command.Right > page.Viewport.Width + .5 && command.Left < page.Viewport.Width) right = command.Left;
        }
        var origin = page.TranslatePoint(default, content);
        content.Clip = origin.HasValue && right > left && (left > 0 || right < page.Viewport.Width)
            ? new RectangleGeometry(new Rect(origin.Value.X + left, 0, right - left, content.Bounds.Height))
            : null;
    }

    private static IEnumerable<Rect> Commands(ScrollViewer page)
    {
        foreach (var button in page.GetLogicalDescendants().OfType<Button>())
            if (button.IsEffectivelyVisible && button.Classes.Contains("ribbon-command") &&
                button.TranslatePoint(default, page) is { } position)
                yield return new Rect(position, button.Bounds.Size);
    }

    private void Move(bool forward)
    {
        if (_page is not { } page) return;
        var left = page.Offset.X;
        var width = page.Viewport.Width;
        var target = forward ? left + width : left - width;
        var commands = Commands(page);
        if (forward)
        {
            var next = commands.FirstOrDefault(b => b.Right > width + .5);
            if (next.Left > 1) target = left + next.Left;
        }
        else
        {
            var previous = commands.LastOrDefault(b => b.Left < -.5);
            if (previous.Right < width - 1) target = left + previous.Right - width;
        }
        page.Offset = new Vector(Math.Clamp(target, 0, Math.Max(0, page.Extent.Width - width)), 0);
    }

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

using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Dock.Avalonia.Controls;
using Dock.Avalonia.Controls.Overlays;
using Dock.Model.Controls;
using Dock.Model.Core;

namespace OpticalSystemDesign.App.Services;

internal static class DockPresentationBindings
{
    internal static HostWindow Configure(HostWindow host)
    {
        // Our MVVM roots don't implement Dock's optional dialog, confirmation
        // and busy services. Leave explicitly registered service layers intact.
        host.Resources["DockDefaultOverlayLayers"] = new OverlayLayerCollection();
        host.DataContextChanged += OnLayoutAssigned;
        return host;
    }

    private static void OnLayoutAssigned(object? sender, EventArgs args)
    {
        if (sender is not HostWindow { DataContext: IRootDock root, Window: { } model } host) return;
        host.DataContextChanged -= OnLayoutAssigned;

        // The host owns this window model even as the root unlinks Window on redock.
        host.Bind(Window.TopmostProperty, new Binding(nameof(IDockWindow.Topmost)) { Source = model });
        if (!string.IsNullOrEmpty(model.Title) || root is not INotifyPropertyChanged layout) return;

        // Focus can be empty while moving a page. Follow both focus and live
        // page renames, keeping a manually supplied window title authoritative.
        INotifyPropertyChanged? focused = null;
        layout.PropertyChanged += OnFocusChanged;
        host.Closed += (_, _) =>
        {
            layout.PropertyChanged -= OnFocusChanged;
            if (focused is not null) focused.PropertyChanged -= OnTitleChanged;
        };
        FollowFocus();

        void OnFocusChanged(object? _, PropertyChangedEventArgs change)
        {
            if (change.PropertyName == nameof(IDock.FocusedDockable)) FollowFocus();
        }

        void FollowFocus()
        {
            if (focused is not null) focused.PropertyChanged -= OnTitleChanged;
            focused = root.FocusedDockable as INotifyPropertyChanged;
            if (focused is not null) focused.PropertyChanged += OnTitleChanged;
            host.Title = root.FocusedDockable?.Title ?? string.Empty;
        }

        void OnTitleChanged(object? _, PropertyChangedEventArgs change)
        {
            if (change.PropertyName == nameof(IDockable.Title)) host.Title = root.FocusedDockable?.Title ?? string.Empty;
        }
    }

    internal static void BindToolHeader(ToolDockControl control, TemplateAppliedEventArgs args)
    {
        if (args.NameScope.Find("PART_DockableControl") is not DockableControl { Children: [ToolChromeControl chrome] })
            return;

        // Fluent keeps the empty group alive for unpinning. Disconnect its
        // header and commands together until an active tool is available again.
        chrome.Bind(Visual.IsVisibleProperty, new Binding { Converter = ObjectConverters.IsNotNull });
        chrome.Bind(StyledElement.DataContextProperty, new Binding(nameof(IDock.ActiveDockable))
        {
            Converter = new FuncValueConverter<IDockable?, object?>(tool => tool is null ? null : control.DataContext)
        });
    }
}

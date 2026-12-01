using System.Runtime.CompilerServices;
using Avalonia.Controls;
using OpticalSystemDesign.App.Controls;

namespace OpticalSystemDesign.App.Services;

internal static class WindowLoadingOperations
{
    private static readonly ConditionalWeakTable<Window, LoadingOverlayHost> Hosts = new();

    internal static LoadingOverlayHost Wrap(Window owner, Control content)
    {
        var host = new LoadingOverlayHost(content);
        Hosts.Add(owner, host);
        owner.Closed += (_, _) => { host.Dispose(); Hosts.Remove(owner); };
        return host;
    }

    internal static bool IsRunning(Window owner) => Hosts.TryGetValue(owner, out var host) && host.IsRunning;

    internal static Task RunAsync(Window owner, string message, Func<Task> operation)
    {
        if (!Hosts.TryGetValue(owner, out var host))
        {
            var content = owner.Content as Control ?? new Border();
            owner.Content = null;
            host = Wrap(owner, content);
            owner.Content = host;
        }
        return host.RunAsync(message, operation);
    }
}

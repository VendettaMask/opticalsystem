using Avalonia;
using Avalonia.Controls;

namespace OpticalSystemDesign.App.Controls;

internal sealed class TitledSquarePlotCard : Grid
{
    internal TextBlock Title { get; }
    internal Control Metrics { get; }

    public TitledSquarePlotCard(TextBlock title, OptionalSquarePlotHost plotHost, Control metrics)
    {
        Title = title;
        Metrics = metrics;
        RowDefinitions = new RowDefinitions("Auto,*,Auto");
        SetRow(plotHost, 1);
        SetRow(metrics, 2);
        Children.Add(title);
        Children.Add(plotHost);
        Children.Add(metrics);
    }

    internal void SetSlots(double titleHeight, double metricHeight)
    {
        RowDefinitions[0].Height = new GridLength(titleHeight);
        RowDefinitions[2].Height = new GridLength(metricHeight);
    }
}

using OpticalSystemDesign.App.Laboratories;

namespace OpticalSystemDesign.App;

public sealed partial class MainWindow
{
    private MicroOpticsWindow? _microOptics;

    private void ShowMicroOptics()
    {
        if (_microOptics is { } existing) { existing.Activate(); return; }
        _microOptics = new MicroOpticsWindow();
        _microOptics.Closed += (_, _) => _microOptics = null;
        _microOptics.Show(this);
    }
}

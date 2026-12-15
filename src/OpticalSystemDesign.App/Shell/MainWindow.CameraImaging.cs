using OpticalSystemDesign.App.Laboratories;

namespace OpticalSystemDesign.App;

public sealed partial class MainWindow
{
    private StrayLightWindow? _strayLightWindow;
    private void ShowStrayLight()
    {
        if (_strayLightWindow is { } existing) { existing.Activate(); return; }
        _strayLightWindow = new StrayLightWindow(_application);
        _strayLightWindow.Closed += (_, _) => _strayLightWindow = null;
        _strayLightWindow.Show(this);
    }

    private CameraImagingWindow? _cameraImagingWindow;
    private void ShowCameraImaging()
    {
        if (_cameraImagingWindow is { } existing) { existing.Activate(); return; }
        _cameraImagingWindow = new CameraImagingWindow(_application);
        _cameraImagingWindow.Closed += (_, _) => _cameraImagingWindow = null;
        _cameraImagingWindow.Show(this);
    }
}

using OpticalSystemDesign.Core.Materials;

namespace OpticalSystemDesign.Core.Domain;

public sealed class OpticalEnvironment : NotifyObject
{
    private bool _matchRefractiveIndexData = true;
    private double _temperatureCelsius = 20.0;
    private double _pressureAtmospheres = 1.0;

    public bool MatchRefractiveIndexData
    {
        get => _matchRefractiveIndexData;
        set => SetProperty(ref _matchRefractiveIndexData, value);
    }

    public double TemperatureCelsius
    {
        get => _temperatureCelsius;
        set
        {
            if (!IsValidTemperature(value)) throw new ArgumentOutOfRangeException(nameof(TemperatureCelsius));
            SetProperty(ref _temperatureCelsius, value);
        }
    }

    public double PressureAtmospheres
    {
        get => _pressureAtmospheres;
        set
        {
            if (!double.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(PressureAtmospheres));
            SetProperty(ref _pressureAtmospheres, value);
        }
    }

    public static bool IsValidTemperature(double celsius) =>
        double.IsFinite(celsius) && IndexEnvironment.AirTemperatureFactor(celsius) > 0;

    internal IndexEnvironment IndexData => new(MatchRefractiveIndexData, TemperatureCelsius, PressureAtmospheres);
}

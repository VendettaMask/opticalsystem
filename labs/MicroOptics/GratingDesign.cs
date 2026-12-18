namespace OpticalSystemDesign.MicroOptics;

public enum GratingScan { Wavelength, Depth }
public enum OrderState { Propagating, Grazing, Evanescent }
public enum PhaseScreenLimit { None, Reflection, Incidence, Media, Pitch }

/// <summary>Vacuum wavelength and relief depth in nm. Period in µm. Signed angles from
/// the normal of each half space towards local +Y. The grooves run along X.</summary>
public sealed record GratingDesign(
    double PeriodUm = 10, double WavelengthNm = 500, double IncidenceDeg = 0,
    double InputIndex = 1, double OutputIndex = 1, bool Reflective = false,
    double DepthNm = 500, double DutyPercent = 50, double DeltaIndex = 0.5,
    int Order = 1, int OrderLimit = 3, GratingScan Scan = GratingScan.Wavelength,
    double Start = 400, double End = 700, int Samples = 151)
{
    public static GratingDesign Spectrometer => new(1000d / 600, 532);
    public static GratingDesign Subwavelength => new(0.4);

    public void Validate()
    {
        if (!double.IsFinite(PeriodUm) || PeriodUm <= 0 || !double.IsFinite(1000 / PeriodUm))
            throw new InvalidDataException("周期和线密度必须为正数。");
        if (!double.IsFinite(WavelengthNm) || WavelengthNm <= 0)
            throw new InvalidDataException("真空波长必须为正数。");
        if (!double.IsFinite(IncidenceDeg) || Math.Abs(IncidenceDeg) >= 90)
            throw new InvalidDataException("入射角必须在 −90° 与 90° 之间。");
        if (!double.IsFinite(InputIndex) || InputIndex <= 0 || !double.IsFinite(OutputIndex) || OutputIndex <= 0)
            throw new InvalidDataException("介质折射率必须为正数。");
        if (!double.IsFinite(DepthNm) || DepthNm < 0 || !double.IsFinite(DeltaIndex) || DeltaIndex < 0)
            throw new InvalidDataException("槽深与折射率差不能为负数。");
        if (!double.IsFinite(DutyPercent) || DutyPercent is < 0 or > 100)
            throw new InvalidDataException("占空比应在 0% 到 100% 之间。");
        if (OrderLimit is < 1 or > 300 || Order < -OrderLimit || Order > OrderLimit)
            throw new InvalidDataException("最大级次为 1 到 300，目标级次须在显示范围内。");
        if (!Enum.IsDefined(Scan) || !double.IsFinite(Start) || !double.IsFinite(End)
            || Start < 0 || (Scan == GratingScan.Wavelength && Start == 0) || End <= Start || Samples is < 2 or > 2001)
            throw new InvalidDataException("扫描起点须小于终点，波长为正，槽深非负，点数为 2 到 2001。");
    }

    private double ExitIndex => Reflective ? InputIndex : OutputIndex;
    private double IncidentY => InputIndex * Math.Sin(IncidenceDeg * (Math.PI / 180));

    public double SolvePeriod(double targetDeg)
    {
        Validate();
        if (Order == 0) throw new InvalidDataException("零级方向与周期无关，无法反算。");
        if (!double.IsFinite(targetDeg) || Math.Abs(targetDeg) > 90)
            throw new InvalidDataException("目标角须在 −90° 到 90° 之间。");
        var change = ExitIndex * Math.Sin(targetDeg * (Math.PI / 180)) - IncidentY;
        var period = WavelengthNm / 1000 * Order / change;
        if (!double.IsFinite(period) || period <= 0 || !double.IsFinite(1000 / period))
            throw new InvalidDataException("没有正周期解，请检查目标角和级次符号。");
        return period;
    }

    // This thin-screen estimate deliberately excludes interface losses and obliquity.
    // Ten in-medium wavelengths is a conservative display policy, not a precision guarantee.
    private PhaseScreenLimit Limit(double wavelengthNm) =>
        Reflective ? PhaseScreenLimit.Reflection :
        IncidenceDeg != 0 ? PhaseScreenLimit.Incidence :
        InputIndex != OutputIndex ? PhaseScreenLimit.Media :
        PeriodUm * InputIndex < wavelengthNm / 100 ? PhaseScreenLimit.Pitch :
        PhaseScreenLimit.None;

    private GratingOrder Calculate(int m, double wavelengthNm, double depthNm)
    {
        var y = (IncidentY + wavelengthNm / 1000 * m / PeriodUm) / ExitIndex;
        var limit = Limit(wavelengthNm);
        if (double.IsNaN(y)) throw new InvalidDataException("参数超出数值范围。");
        // Detect cutoff before any geometric ray-tracing fallback to the specular order.
        if (Math.Abs(y) > 1 + 2e-15)
            return new(m, wavelengthNm, depthNm, OrderState.Evanescent, null, null, null, null, limit);
        if (Math.Abs(y) >= 1 - 2e-15)
            return new(m, wavelengthNm, depthNm, OrderState.Grazing, Math.CopySign(90, y),
                Math.Sign(y), 0, null, limit);

        double? efficiency = null;
        if (limit == PhaseScreenLimit.None)
        {
            var fraction = DutyPercent / 100;
            var cycles = DeltaIndex * depthNm / wavelengthNm;
            if (!double.IsFinite(cycles)) throw new InvalidDataException("参数超出数值范围。");
            var phase = Math.Sin(Math.PI * Math.IEEERemainder(cycles, 1));
            var weight = 4 * phase * phase;
            var eta = m == 0 ? 1 - weight * fraction * (1 - fraction)
                : weight * Math.Pow(Math.Sin(Math.PI * Math.IEEERemainder(m * fraction, 1)) / (Math.PI * m), 2);
            efficiency = 100 * Math.Clamp(eta, 0, 1);
        }
        return new(m, wavelengthNm, depthNm, OrderState.Propagating, Math.Asin(y) * (180 / Math.PI),
            y, (Reflective ? -1 : 1) * Math.Sqrt(1 - y * y), efficiency, limit);
    }

    public GratingSimulation Simulate()
    {
        Validate();
        var orders = Enumerable.Range(-OrderLimit, 2 * OrderLimit + 1)
            .Select(m => Calculate(m, WavelengthNm, DepthNm)).ToArray();
        var scan = new GratingOrder[Samples];
        for (int i = 0; i < Samples; i++)
        {
            var x = i == Samples - 1 ? End : Start + (End - Start) * (i / (Samples - 1d));
            scan[i] = Scan == GratingScan.Wavelength ? Calculate(Order, x, DepthNm) : Calculate(Order, WavelengthNm, x);
        }
        return new(this, orders, scan);
    }
}

public sealed record GratingOrder(int Order, double WavelengthNm, double DepthNm, OrderState State,
    double? AngleDeg, double? Y, double? Z, double? EfficiencyPercent, PhaseScreenLimit Limit);

public sealed record GratingSimulation(GratingDesign Design, IReadOnlyList<GratingOrder> Orders,
    IReadOnlyList<GratingOrder> Sweep)
{
    public GratingOrder Target => Orders[Design.Order + Design.OrderLimit];
}

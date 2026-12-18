using System.Globalization;
using System.Numerics;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;

namespace OpticalSystemDesign.Tests;

public sealed class SurfaceCoatingPhaseTests
{
    [Theory]
    [InlineData(.7, 7, 0)]
    [InlineData(.7, 7, 35)]
    [InlineData(.7, 7, 75)]
    [InlineData(.7, 7, 89)]
    [InlineData(.2, 4, 40)]
    [InlineData(1.5, 0, 20)]
    [InlineData(1.5, 0, 75)]
    public void ReflectionUsesTangentialElectricFieldAndPositiveTimeConvention(double index, double extinction, double angle)
    {
        var solver = new CoherentThinFilmSolver(N(1), N(index, extinction), []);
        var data = Run(solver, true, angle, angle + .1, 2);
        for (var j = 0; j < 2; j++)
        {
            // Independent Fresnel boundary equations with n-ik, exp(+iωt).
            var expected = Interface(new(index, -extinction), angle, j == 1);
            Assert.InRange(Math.Abs(Phase(expected) - data.PlotSeries[j].Points[0].Y), 0, 1e-10);
            Assert.Equal(data.PlotSeries[j].Points[0].Y, Value(data, 0, j + 1), 8);
        }
        Assert.Equal("Tangential E, exp(+iωt)", data.Values["Phase convention"]);
    }

    [Theory]
    [InlineData(0, 450)]
    [InlineData(32, 550)]
    [InlineData(60, 700)]
    public void TransmissionUsesTheActualFilmThicknessAngleAndWavelength(double angle, double wavelength)
    {
        const double index = 1.5, thickness = 111;
        var solver = new CoherentThinFilmSolver(N(index), N(index), [new(N(index), thickness)]);
        var data = Run(solver, false, angle, angle + .1, 2, wavelength);
        var expected = Wrap(-360 * index * thickness * Math.Cos(angle * Math.PI / 180) / wavelength);
        foreach (var curve in data.PlotSeries) Assert.InRange(Math.Abs(expected - curve.Points[0].Y), 0, 1e-10);
    }

    [Theory]
    [InlineData(ThinFilmPolarization.S)]
    [InlineData(ThinFilmPolarization.P)]
    public void AbsorbingFilmMatchesIndependentAiryFieldAndDoesNotChangeTransportOrPower(ThinFilmPolarization pol)
    {
        const double angle = 45, wavelength = 550, thickness = 87;
        var solver = new CoherentThinFilmSolver(N(1), N(1.5), [new(N(2.1, .15), thickness)]);
        var before = solver.EvaluateAmplitude(wavelength, angle, pol);
        var radians = angle * Math.PI / 180;
        Complex[] n = [1, new(2.1, -.15), 1.5];
        var q = n.Select(v => Complex.Sqrt(v * v - Math.Pow(Math.Sin(radians), 2))).ToArray();
        var y = q.Select((v, i) => pol == ThinFilmPolarization.S ? v : n[i] * n[i] / v).ToArray();
        var r01 = (y[0] - y[1]) / (y[0] + y[1]);
        var r12 = (y[1] - y[2]) / (y[1] + y[2]);
        var propagation = Complex.Exp(-Complex.ImaginaryOne * 2 * Math.PI * q[1] * thickness / wavelength);
        var expected = (r01 + r12 * propagation * propagation) / (1 + r01 * r12 * propagation * propagation);
        var data = Run(solver, true, angle, angle + .1, 2);
        Assert.InRange(Math.Abs(Phase(expected) - data.PlotSeries[(int)pol].Points[0].Y), 0, 1e-10);
        var reflection = Run(solver, true, angle, angle + .1, 2, key: SurfaceCoatingAnalysis.Reflection);
        var transmission = Run(solver, false, angle, angle + .1, 2, key: SurfaceCoatingAnalysis.Transmission);
        Assert.Equal(expected.Magnitude * expected.Magnitude, reflection.PlotSeries[(int)pol].Points[0].Y, 12);
        Assert.Equal(before.Power.Transmittance, transmission.PlotSeries[(int)pol].Points[0].Y, 12);
        Assert.Equal(before, solver.EvaluateAmplitude(wavelength, angle, pol));
    }

    [Fact]
    public void BrewsterZeroIsUndefinedAndDoesNotConnectAcrossTheGap()
    {
        var brewster = Math.Atan(1.5) * 180 / Math.PI;
        var data = Run(new(N(1), N(1.5), []), true, brewster - 1, brewster + 1, 3);
        Assert.Equal("—", data.Table!.Rows[1][2]);
        var p = data.PlotSeries.Where(c => c.Name == "P").ToArray();
        Assert.Equal(2, p.Length); Assert.All(p, c => Assert.Single(c.Points));
        Assert.All(data.PlotSeries.Where(c => c.Name == "S").SelectMany(c => c.Points), v => Assert.Equal(180, v.Y));
    }

    [Fact]
    public void WrappedTransmissionHasGapsInsteadOfVerticalLinesAndZeroReflectionHasNoPhase()
    {
        var solver = new CoherentThinFilmSolver(N(1.5), N(1.5), [new(N(1.5), 225)]);
        var data = Run(solver, false, 0, 60, 121);
        Assert.Equal(4, data.PlotSeries.Count);
        foreach (var curve in data.PlotSeries)
            foreach (var pair in curve.Points.Zip(curve.Points.Skip(1)))
                Assert.InRange(Math.Abs(pair.First.Y - pair.Second.Y), 0, 180);
        Assert.Equal(AnalysisOutcome.Unavailable, Run(solver, true, 0, 60, 121).Outcome);
    }

    [Fact]
    public void SavedMirrorDesignUsesBothPhysicalPolarizationsAcrossTheFullAngleSweep()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Examples", "Sequential");
        var optic = new Optic();
        optic.ApplySnapshot(ZemaxZmxReader.Import(File.ReadAllText(Path.Combine(path, "Zoom systems", "Mirror zoom.zmx"))).ToSnapshot());
        var runtime = new Application.Runtime.WorkbenchRuntime(optic);
        var settings = new Dictionary<string, string>
        {
            ["SurfaceIndex"] = "3",
            ["MinimumAngle"] = "0",
            ["MaximumAngle"] = "90",
            ["Samples"] = "361",
            ["CoatingFile"] = Path.Combine(path, "Coatings", "MIRROR.coating.json")
        };
        var data = runtime.BuildAnalysisData(SurfaceCoatingAnalysis.Phase, settings);
        Assert.Equal(AnalysisOutcome.Success, data.Outcome);
        Assert.Equal(361, data.Table!.Rows.Count); Assert.Equal(2, data.PlotSeries.Count);
        for (var i = 0; i < data.Table.Rows.Count; i++)
        {
            var row = data.Table.Rows[i];
            for (var j = 0; j < 2; j++)
            {
                var point = data.PlotSeries[j].Points[i];
                var expected = Phase(Interface(new(.7, -7), point.X, j == 1));
                Assert.InRange(Math.Abs(expected - point.Y), 0, 1e-10);
                // The table stores G12 text; avoid decimal midpoint-rounding assertions.
                Assert.InRange(Math.Abs(expected - double.Parse(row[j + 1], CultureInfo.InvariantCulture)), 0, 1e-9);
            }
        }
        Assert.Equal(data.PlotSeries[0].Points[0].Y, data.PlotSeries[1].Points[0].Y, 12);
        Assert.InRange(data.PlotSeries[0].Points[0].Y, 163, 165);
        Assert.InRange(data.PlotSeries[0].Points[^1].Y, 179, 180);
        Assert.InRange(data.PlotSeries[1].Points[^1].Y, 0, 5);
        Assert.All(data.PlotSeries[1].Points.Zip(data.PlotSeries[1].Points.Skip(1)), pair => Assert.True(pair.First.Y > pair.Second.Y));
    }

    private static AnalysisData Run(CoherentThinFilmSolver solver, bool mirror, double min, double max, int samples,
        double wave = 550, string key = SurfaceCoatingAnalysis.Phase)
    {
        var optic = PolarizationAnalysisIntegrationTests.Plate();
        optic.SurfaceGroup.Items[1].IsReflective = mirror;
        return new SurfaceCoatingAnalysis(optic, key, new(MinimumAngle: min, MaximumAngle: max, Samples: samples, FixedWavelengthNm: wave),
            (_, _) => new("test physical stack", solver.Evaluate, solver.EvaluateAmplitude)).GenerateData();
    }

    private static ConstantIndexMaterial N(double n, double k = 0) => new("test", n, k);
    private static double Value(AnalysisData data, int row, int column) => double.Parse(data.Table!.Rows[row][column], CultureInfo.InvariantCulture);
    private static double Wrap(double value) { var phase = Math.IEEERemainder(value, 360); return phase <= -180 ? 180 : phase; }
    private static double Phase(Complex value) => Wrap(Math.Atan2(value.Imaginary, value.Real) * 180 / Math.PI);
    private static Complex Interface(Complex substrate, double angle, bool p)
    {
        var radians = angle * Math.PI / 180;
        var q = Complex.Sqrt(substrate * substrate - Math.Pow(Math.Sin(radians), 2));
        var admittance = p ? substrate * substrate / q : q;
        var incidentAdmittance = p ? 1 / Math.Cos(radians) : Math.Cos(radians);
        return (incidentAdmittance - admittance) / (incidentAdmittance + admittance);
    }
}

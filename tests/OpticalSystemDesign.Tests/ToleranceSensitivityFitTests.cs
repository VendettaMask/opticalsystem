using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Tolerancing;

namespace OpticalSystemDesign.Tests;

public sealed class ToleranceSensitivityFitTests
{
    [Theory]
    [InlineData(299, false)]
    [InlineData(300, true)]
    [InlineData(2500, true)]
    [InlineData(2501, false)]
    public async Task CatalogAbbeRequiresAllWorkingWavelengthsInBand(double nm, bool valid)
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var wave = app.Prescription.GetWavelengths().First(w => !w.IsPrimary);
        app.Prescription.UpdateWavelength(wave with { Nanometers = nm });
        var abbe = new ToleranceOperandDto(7, true, ToleranceOperandKind.AbbeNumber, 3, -.4, .4);
        var index = new ToleranceOperandDto(8, true, ToleranceOperandKind.RefractiveIndex, 3, -.001, .001);
        var request = new TolerancingRequestDto(3, 0, 0, 0, 42, 0, [abbe, index]);
        var result = app.Tolerancing.ValidateOperands(request.Operands!);
        Assert.Equal(valid, result.IsValid);
        Assert.Equal(valid, app.Tolerancing.ValidateStudy(request).IsValid);
        Assert.True(app.Tolerancing.ValidateOperands([abbe with { Enabled = false }, index]).IsValid);
        if (valid) return;
        var message = Assert.Single(result.Messages);
        Assert.Contains("第 7 行", message);
        Assert.Contains("TABB", message);
        Assert.Contains("表面 3", message);
        Assert.Contains("S-TIL25", message);
        Assert.Contains($"{nm} nm", message);
        Assert.Contains("300–2500 nm", message);
        await Assert.ThrowsAsync<ArgumentException>(() => app.Tolerancing.RunAsync(request));
        await Assert.ThrowsAsync<ArgumentException>(() => app.Tolerancing.RunAsync(request with
            { Mode = ToleranceAnalysisMode.SkipSensitivity, Trials = 2 }));
        var onlyIndex = await app.Tolerancing.RunAsync(request with { Operands = [index] });
        Assert.NotEqual("0", Assert.Single(onlyIndex.SensitivityRows).DeltaMerit);
        app.Prescription.UpdateWavelength(wave);
        Assert.True(app.Tolerancing.ValidateStudy(request).IsValid);
        Assert.NotEqual("0", Assert.Single((await app.Tolerancing.RunAsync(request with { Operands = [abbe] })).SensitivityRows).DeltaMerit);
    }

    [Theory]
    [InlineData(3, -2, 1)]
    [InlineData(5, -2, 3)]
    [InlineData(5, .5, 1.5)]
    [InlineData(3, -3, -1)]
    [InlineData(5, -1e-7, 1e-7)]
    public void FitsPhysicalPowersOnEquallySpacedSamples(int terms, double min, double max)
    {
        var size = Math.Max(Math.Abs(min), Math.Abs(max));
        double Value(double x) => Enumerable.Range(0, terms).Sum(k => (k + 1) * Math.Pow(x / size, k));
        var calls = 0;
        var fit = SensitivityPolynomial.Fit(terms, min, max, Value(min), Value(max), (positive, scale) =>
        {
            calls++;
            Assert.InRange(scale, 0, 1);
            return Value((positive ? max : min) * scale);
        })!;
        Assert.Equal(terms - 1, calls);
        Assert.Equal(terms + 1, fit.Samples.Count);
        Assert.InRange(fit.RmsResidual!.Value, 0, 1e-11);
        for (int i = 0; i < terms; i++)
            Assert.Equal(i + 1.0, fit.Coefficients[i] * Math.Pow(size, i), 9);
        for (int i = 0; i <= terms; i++)
        {
            var sample = fit.Samples[i];
            Assert.Equal(min + i * (max - min) / terms, sample.Delta, 12);
            Assert.Equal(Value(sample.Delta), sample.Fitted, 10);
        }
    }

    [Fact]
    public void OutOfBandSecondaryConfigurationIdentifiesTheAffectedConfiguration()
    {
        var data = File.ReadAllText(ZmxToleranceImportTests.Manufacturing);
        var first = new ZemaxZmxImporter().Import(data).ToSnapshot();
        var second = new ZemaxZmxImporter().Import(data.Replace("WAVM 1 0.46000000000000002 ", "WAVM 1 0.299 ")).ToSnapshot();
        var request = new TolerancingRequestDto(3, 0, 0, 0, 9, 0,
            [new(1, true, ToleranceOperandKind.AbbeNumber, 3, -.4, .4)],
            ConfigurationSettings: new(ToleranceConfigurationScope.All));
        var error = Assert.Throws<ArgumentException>(() => WorkbenchRuntime.ValidateJointTolerancing(
            new([first, second], 1, [], [], []), request)).Message;
        Assert.Contains("配置 2", error);
        Assert.Contains("TABB", error);
        Assert.Contains("299 nm", error);
    }

    [Fact]
    public void ReportsRealLeastSquaresResidualAndDoesNotFabricateDegenerateFits()
    {
        // A cubic projected on the quadratic basis at ±1 and ±1/3 has slope 41/45.
        var fit = SensitivityPolynomial.Fit(3, -1, 1, -1, 1, (pos, s) => Math.Pow(pos ? s : -s, 3))!;
        Assert.Equal(41d / 45, fit.Coefficients[1], 12);
        Assert.True(fit.RmsResidual > 0);
        Assert.Empty(SensitivityPolynomial.Fit(5, 0, 0, 2, 2, (_, _) => throw new Exception())!.Coefficients);
        Assert.Null(SensitivityPolynomial.Fit(3, -1, 1, 2, 2, (_, _) => double.NaN)!.RmsResidual);
        Assert.Null(SensitivityPolynomial.Fit(0, -1, 1, 2, 2, (_, _) => throw new Exception()));
    }

    [Theory]
    [InlineData(3, false)]
    [InlineData(5, true)]
    public async Task SamplesMatchIndependentEndpointRunsAndLeaveTrialsAlone(int terms, bool joint)
    {
        using var app = WorkbenchApplication.Create("cooke");
        if (joint)
        {
            var second = app.MultiConfiguration.Add();
            app.MultiConfiguration.SetThickness(second, 1, app.Prescription.GetSurfaces()[1].Thickness + .2);
        }
        var revision = app.Events.Revision;
        var row = new ToleranceOperandDto(1, true, ToleranceOperandKind.Thickness, 1, -.07, .1);
        var request = new TolerancingRequestDto(1, 0, 0, 2, 512, 0, [row],
            ConfigurationSettings: joint ? new(ToleranceConfigurationScope.All) : null);
        Assert.False(app.Tolerancing.ValidateStudy(request with { PolynomialTerms = 4 }).IsValid);
        var baseline = await app.Tolerancing.RunAsync(request);
        var result = await app.Tolerancing.RunAsync(request with { PolynomialTerms = terms });
        var actual = Assert.Single(result.SensitivityRows);
        var original = Assert.Single(baseline.SensitivityRows);
        Assert.Null(original.Polynomial);
        Assert.Equal(original.NegativeMerit, actual.NegativeMerit);
        Assert.Equal(original.PositiveMerit, actual.PositiveMerit);
        Assert.Equal(baseline.TrialRows.Select(r => r.CriterionValue), result.TrialRows.Select(r => r.CriterionValue));
        var fit = Assert.IsType<SensitivityPolynomial>(actual.Polynomial);
        Assert.Equal(terms + 1, fit.Samples.Count);
        foreach (var sample in fit.Samples.Skip(1).SkipLast(1))
        {
            var direct = await app.Tolerancing.RunAsync(request with
            {
                Trials = 0, Operands = [row with { Minimum = sample.Delta }]
            });
            Assert.Equal(double.Parse(direct.SensitivityRows[0].NegativeMerit, CultureInfo.InvariantCulture), sample.Criterion, 10);
        }
        Assert.Equal(revision, app.Events.Revision);
    }
}

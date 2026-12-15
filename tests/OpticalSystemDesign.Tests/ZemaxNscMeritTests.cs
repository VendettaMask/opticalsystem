using System.Security.Cryptography;
using System.Text;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.NonSequential;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class ZemaxNscMeritTests(ITestOutputHelper log)
{
    private static string Root => Path.Combine(AppContext.BaseDirectory, "Examples", "NonSequential");

    [Fact]
    public void FreeformDesignTracesTheSelectedSourceAndEvaluatesAllArchivedRows()
    {
        var path = Path.Combine(Root, "Miscellaneous", "Freeform optimization.zmx");
        var document = ZemaxNonSequentialReader.Read(path).OpenDocument();
        var original = document.OriginalDesign!;
        var settings = document.TraceSettings;
        var result = ZemaxNscMeritEvaluator.Evaluate(document, new MaterialRegistry());
        foreach (var row in result.Rows)
            log.WriteLine($"{row.Number} {row.Keyword} {row.Status} {row.Value:R} {row.Unit} {row.Detail}");
        Assert.True(result.Complete);
        Assert.Equal(1, result.TraceCount);
        Assert.Equal(original.MeritFunction.Select(r => r.Line), result.Rows.Select(r => r.Line));
        Assert.Contains("100000", result.Rows[3].Detail);
        Assert.Equal("°", result.Rows[6].Unit);
        Assert.InRange(result.Rows[6].Value!.Value, 1e-8, 90);
        Assert.Equal("lm", result.Rows[8].Unit);
        Assert.InRange(result.Rows[8].Value!.Value, 1e-8, 1.000001);
        Assert.Equal(1 / result.Rows[8].Value!.Value, result.Rows[9].Value);
        Assert.Equal(new[] { 50d, 20d, 2d }, result.Rows.Where(r => r.Keyword == "FREZ").Select(r => r.Target));
        Assert.Same(settings, document.TraceSettings);
        Assert.Equal(File.ReadAllBytes(path), Convert.FromBase64String(original.OriginalFileBase64));
    }

    [Fact]
    public void LightningTraceCannotReadAnOrdinaryTraceOrMakeItsDependentConstraintPass()
    {
        var path = Path.Combine(Root, "LightningTrace", "Lightning Trace Optimization Demonstration.ZMX");
        var document = ZemaxNonSequentialReader.Read(path).OpenDocument();
        var result = ZemaxNscMeritEvaluator.Evaluate(document, new MaterialRegistry());
        Assert.False(result.Complete);
        Assert.Equal(0, result.TraceCount);
        Assert.Equal(new[] { "Comment", "Comment", "Evaluated", "Unsupported", "Blocked", "Blocked", "Blocked" },
            result.Rows.Select(r => r.Status));
        Assert.All(result.Rows.Skip(3), row => Assert.Null(row.Value));
        Assert.Equal(1000, result.Rows[5].Target);
    }

    [Fact]
    public void ClearingAndSelectingTheSourceReplacesFluxAndAllDerivedStatistics()
    {
        var document = Scene("""
            NSDD 1 0 0 0 0 0 0 0 0 0
            NSTR 1 0 0 0 0 0 0 0 0 0
            NSDD 1 3 0 0 0 0 0 0 0 0
            OPGT 3 0 0 0 0 0 3 1 0 0
            OPGT 3 0 0 0 0 0 5 1 0 0
            NSDD 1 3 -9 1 0 0 0 1 0 0
            NSDD 1 3 -9 2 0 0 0 1 0 0
            NSDD 1 0 0 0 0 0 0 0 0 0
            NSTR 1 2 0 0 0 0 0 0 0 0
            NSDD 1 3 0 0 0 0 0 0 0 0
            NSDD 1 3 -9 1 0 0 0 1 0 0
            """);
        var result = ZemaxNscMeritEvaluator.Evaluate(document, new MaterialRegistry());
        Assert.True(result.Complete);
        Assert.Equal(2, result.TraceCount);
        Assert.Equal(4, result.Rows[2].Value);
        Assert.Equal(3, result.Rows[3].Value);
        Assert.Equal(4, result.Rows[4].Value);
        // The physical intercepts are at +/-0.8 mm. The two detector cells
        // have centres +/-1 mm and +/-15 degrees, with power ratio 1:3.
        Assert.Equal(Math.Sqrt(.75), result.Rows[5].Value!.Value, 11);
        Assert.Equal(15 * Math.Sqrt(.75), result.Rows[6].Value!.Value, 10);
        Assert.Equal(3, result.Rows[9].Value);
        Assert.Equal(0, result.Rows[10].Value);
    }

    [Fact]
    public void InvalidOrMissingTraceNeverReusesEarlierPixelsAndCancellationIsObserved()
    {
        var document = Scene("""
            NSDD 1 0 0 0 0 0 0 0 0 0
            NSTR 1 2 0 0 0 1 0 0 0 0
            NSLT 1 0 1 0 0 0 0 0 0 0
            NSDD 1 3 0 0 0 0 0 0 0 0
            RECI 4 1 0 0 0 0 0 1 0 0
            NSDD 1 0 0 0 0 0 0 0 0 0
            NSTR 1 3 0 0 0 1 0 0 0 0
            NSDD 1 3 0 0 0 0 0 0 0 0
            """);
        var registry = new MaterialRegistry();
        var result = ZemaxNscMeritEvaluator.Evaluate(document, registry);
        Assert.Equal(1, result.TraceCount);
        foreach (var i in new[] { 3, 4, 6, 7 })
        {
            Assert.Equal("Blocked", result.Rows[i].Status);
            Assert.Null(result.Rows[i].Value);
        }
        Assert.Throws<OperationCanceledException>(() =>
            ZemaxNscMeritEvaluator.Evaluate(document, registry, new CancellationToken(true)));
    }

    [Fact]
    public void UnknownArgumentsCannotEvaluateAConstraintOrReuseStaleDetectorData()
    {
        var document = Scene("""
            NSDD 1 0 0 0 0 0 0 0 0 0
            NSTR 1 0 0 0 0 0 0 0 0 0
            NSDD 1 3 0 0 0 0 0 0 0 0
            RECI 3 2 0 0 0 0 0 1 0 0
            OPGT 3 0 1 0 0 0 4 1 0 0
            OPGT 4 0 0 0 0 0 4 1 0 0
            NSDD 1 0 0 0 0 .5 0 0 0 0
            NSDD 1 3 0 0 0 0 0 0 0 0
            """);
        var result = ZemaxNscMeritEvaluator.Evaluate(document, new MaterialRegistry());
        Assert.False(result.Complete);
        Assert.Equal(4, result.Rows[2].Value);
        Assert.Equal(new[] { "Unsupported", "Unsupported", "Blocked", "Unsupported", "Blocked" },
            result.Rows.Skip(3).Select(row => row.Status));
        Assert.All(result.Rows.Skip(3), row => Assert.Null(row.Value));
    }

    [Fact]
    public void FreeformBoundsIncludeInteriorExtremaAndUseTheOriginalLensUnit()
    {
        var document = Scene("""
            NSDD 1 0 0 0 0 0 0 0 0 0
            NSTR 1 1 0 0 0 0 0 0 0 0
            FREZ 1 4 1 3 0 0 .3 1 0 0
            FREZ 1 4 5 3 0 0 .2 1 0 0
            FREZ 1 4 4 2 0 0 .2 1 0 0
            """, "CM");
        var profile = new FreeformZParameters([new(0, 2), new(1, 4), new(2, 2), new(3, 1), new(4, 2)]);
        document.Insert(document.Objects.Count, NonSequentialObjectDefinition.Create(NonSequentialObjectKind.FreeformZ) with
            { Parameters = profile, Enabled = false });
        var result = ZemaxNscMeritEvaluator.Evaluate(document, new MaterialRegistry());
        Assert.True(result.Complete);
        Assert.Equal(.4, result.Rows[2].Value);
        var samples = profile.Pieces.SelectMany(s => Enumerable.Range(0, 10001).Select(i => s.At(i / 10000d))).ToArray();
        Assert.True(samples.Max() > 4 && samples.Min() < 1);
        Assert.InRange(Math.Abs(samples.Max() / 10 - result.Rows[3].Value!.Value), 0, 1e-8);
        Assert.InRange(Math.Abs(samples.Min() / 10 - result.Rows[4].Value!.Value), 0, 1e-8);
    }

    private static NonSequentialDocument Scene(string operands, string unit = "MM")
    {
        var bytes = Encoding.UTF8.GetBytes($"MODE NSC\nUNIT {unit} X W X\nSURF 1\nPOPS 0\n{operands}\nTOL TOFF\n");
        var archive = new ZemaxNscOriginalDesign("probe.zmx", Convert.ToBase64String(bytes), Convert.ToHexString(SHA256.HashData(bytes)));
        static NonSequentialObjectDefinition Source(double sign, double power) =>
            NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
            {
                Parameters = new SourceRayParameters(power, LocalOrigin: new(sign * .4, 0, -2),
                    LocalDirection: new(sign * .2, 0, 1))
            };
        var sensor = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            { Parameters = new DetectorRectangleParameters(12, 12, 6, 6, FrontOnly: false) };
        return new("merit", [new("green", 555, 1, true)], [Source(-1, 1), Source(1, 3), sensor], originalDesign: archive);
    }
}

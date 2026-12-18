using System.Numerics;
using System.Text.Json;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Rays;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialPolarizedLambertianTests(ITestOutputHelper output)
{
    [Fact]
    public void ScatteredCoherencyMatchesEveryIndependentNativeMirrorAndGlassBranch()
    {
        using var reference = JsonDocument.Parse(File.ReadAllText(Path.Combine(NonSequentialPolarDetectorTests.Evidence,
            "native-lambertian-polarization/native-lambertian-polarization.json")));
        var reports = new List<object>();
        foreach (var sample in reference.RootElement.EnumerateArray()) foreach (var ray in sample.GetProperty("rays").EnumerateArray())
        {
            var segments = ray.GetProperty("segments").EnumerateArray().ToArray();
            foreach (var diffuse in segments.Where(s => s.GetProperty("status").GetString()!.Contains("ScatteredFrom")))
            {
                var specular = segments.FirstOrDefault(s => s.GetProperty("segmentParent").GetInt32() == diffuse.GetProperty("segmentParent").GetInt32()
                    && s.GetProperty("segmentLevel").GetInt32() == diffuse.GetProperty("segmentLevel").GetInt32()
                    && s.GetProperty("index").GetDouble() == diffuse.GetProperty("index").GetDouble()
                    && !s.GetProperty("status").GetString()!.Contains("ScatteredFrom"));
                Assert.NotEqual(JsonValueKind.Undefined, specular.ValueKind);
                ComplexElectricField E(JsonElement s) => new(new(s.GetProperty("exr").GetDouble(), -s.GetProperty("exi").GetDouble()),
                    new(s.GetProperty("eyr").GetDouble(), -s.GetProperty("eyi").GetDouble()), new(s.GetProperty("ezr").GetDouble(), -s.GetProperty("ezi").GetDouble()));
                var initial = E(specular); initial *= 1 / Math.Sqrt(initial.SquaredNorm);
                var state = new NonSequentialFieldState(NonSequentialComplexVector.From(initial), new(default, default), "independent native field");
                var k = new Vector3D(diffuse.GetProperty("l").GetDouble(), diffuse.GetProperty("m").GetDouble(), diffuse.GetProperty("n").GetDouble());
                var result = state.ProjectTransverse(k); var expected = E(diffuse); expected *= 1 / Math.Sqrt(expected.SquaredNorm);
                Complex[] Components(ComplexElectricField e) => [e.X, e.Y, e.Z]; var a = Components(result.First.Field); var b = Components(expected);
                double maximum = 0; for (var i = 0; i < 3; i++) for (var j = 0; j < 3; j++) maximum = Math.Max(maximum, Complex.Abs(a[i] * Complex.Conjugate(a[j]) - b[i] * Complex.Conjugate(b[j])));
                reports.Add(new { shape = sample.GetProperty("shape").GetString(), parent = diffuse.GetProperty("segmentParent").GetInt32(), maximum });
                Assert.InRange(maximum, 0, 1e-10); Assert.InRange(Math.Abs(result.Power - 1), 0, 1e-14);
            }
        }
        Assert.True(reports.Count >= 20); output.WriteLine(JsonSerializer.Serialize(reports));
        if (Environment.GetEnvironmentVariable("NSC_POLAR_EVIDENCE") is { Length: > 0 } folder)
        { Directory.CreateDirectory(folder); File.WriteAllText(Path.Combine(folder, "polarized-lambertian-errors.json"), JsonSerializer.Serialize(reports)); }
    }

    [Fact]
    public void MixedModeProjectionRetainsBothModesAndRejectsAnUndefinedTransverseField()
    {
        var mixed = new NonSequentialFieldState(new(new(Math.Sqrt(.5), 0, 0), default), new(new(0, Math.Sqrt(.5), 0), default), "mixed");
        var k = new Vector3D(.3, .4, Math.Sqrt(.75)); var result = mixed.ProjectTransverse(k);
        Assert.InRange(Math.Abs(result.Power - 1), 0, 1e-14); Assert.True(result.First.Field.SquaredNorm > 0); Assert.True(result.Second.Field.SquaredNorm > 0);
        foreach (var field in new[] { result.First.Field, result.Second.Field })
            Assert.InRange(Complex.Abs(field.X * k.X + field.Y * k.Y + field.Z * k.Z), 0, 1e-15);
        var parallel = new NonSequentialFieldState(new(new(1, 0, 0), default), new(default, default), "singular");
        Assert.Throws<InvalidOperationException>(() => parallel.ProjectTransverse(new(1, 0, 0)));
    }
}

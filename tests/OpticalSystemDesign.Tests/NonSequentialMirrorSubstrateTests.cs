using System.Numerics;
using System.Text.Json;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;
using Xunit.Abstractions;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialMirrorSubstrateTests(ITestOutputHelper output)
{
    [Fact]
    public async Task ImportedMirrorPowerDirectionAndPolarizationMatchIndependentNativeControlsAndReopen()
    {
        var folder = Path.Combine(ProductDependencyArchitectureTests.RepositoryRoot(), "validation/rechecks/2026-12-05/nsc-completion/mirror-controls");
        using var references = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "native-mirror-rays.json")));
        using var files = new CameraSensorFileTests.TemporaryFiles();
        foreach (var reference in references.RootElement.EnumerateArray())
        {
            var file = reference.GetProperty("file").GetString()!;
            var import = ZemaxNonSequentialReader.Read(Path.Combine(folder, file));
            Assert.True(import.CanApply, string.Join("\n", import.Diagnostics));
            var doc = import.Document!; var angle = reference.GetProperty("angle").GetDouble(); var theta = 2 * angle * Math.PI / 180;
            var direction = new Vector3D(0, Math.Sin(theta), -Math.Cos(theta));
            var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
            {
                LocalCoordinateSystem = new(10 * direction, RotationXDegrees: 180 + 2 * angle),
                Parameters = new DetectorRectangleParameters(200, 200, 1, 1, FrontOnly: false)
            };
            doc.Insert(doc.Objects.Count, detector);
            Assert.NotNull(doc.Objects[1].Parameters.MirrorSubstrate);
            var actual = new NonSequentialDocumentTracer().Trace(doc, Optic.CreateBlank().Materials);
            var native = reference.GetProperty("segments").EnumerateArray().Last();
            var power = native.GetProperty("intensity").GetDouble();
            var powerError = Math.Abs(actual.EnergyBalance.DetectorPowerWatts - power);
            Assert.InRange(powerError, 0, 1e-10);
            var last = Assert.Single(actual.Branches).Segments.Last();
            var incident = Assert.IsType<NonSequentialIncidentField>(last.IncidentField);
            var first = incident.State.First.Field; var second = incident.State.Second.Field;
            Complex[] Components(OpticalSystemDesign.Core.Rays.ComplexElectricField e) => [e.X, e.Y, e.Z];
            var a = Components(first); var b = Components(second);
            // Convert the native positive-time phasor to Core's negative-time
            // convention. The coherency matrix removes only a common phase;
            // relative Jones phase, ellipticity and all powers are retained.
            var expected = new[] { "x", "y", "z" }.Select(c => new Complex(native.GetProperty("e" + c + "r").GetDouble(), -native.GetProperty("e" + c + "i").GetDouble())).ToArray();
            double coherencyError = 0;
            for (var i = 0; i < 3; i++) for (var j = 0; j < 3; j++)
                coherencyError = Math.Max(coherencyError, Complex.Abs(incident.PowerWatts * (a[i] * Complex.Conjugate(a[j]) + b[i] * Complex.Conjugate(b[j])) - expected[i] * Complex.Conjugate(expected[j])));
            var k = new Vector3D(native.GetProperty("l").GetDouble(), native.GetProperty("m").GetDouble(), native.GetProperty("n").GetDouble());
            var directionError = (last.OutgoingDirection - k).Length;
            output.WriteLine(JsonSerializer.Serialize(new { file, powerError, coherencyError, directionError }));
            Assert.InRange(coherencyError, 0, 1e-10); Assert.InRange(directionError, 0, 1e-12);
            var saved = files.Path(file + ".staropt"); await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()], 0, NonSequentialDocument: doc), saved);
            NonSequentialGaussianScatteringTests.RejectDowngrade(saved, 62);
            var restored = (await StarOptProjectStore.LoadAsync(saved)).NonSequentialDocument!;
            var after = new NonSequentialDocumentTracer().Trace(restored, Optic.CreateBlank().Materials);
            Assert.Equal(JsonSerializer.Serialize(actual.Detectors), JsonSerializer.Serialize(after.Detectors));
            Assert.Equal(actual.EnergyBalance, after.EnergyBalance);
        }
    }

    [Fact]
    public void InvalidSubstratesAndNonReflectiveAttachmentsCannotBecomeExecutable()
    {
        Assert.Throws<InvalidDataException>(() => new NonSequentialMirrorSubstrate(0, 7));
        Assert.Throws<InvalidDataException>(() => new NonSequentialMirrorSubstrate(1, -1));
        var source = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay);
        Assert.Throws<InvalidDataException>(() => new NonSequentialDocument("invalid", [new("green", 550, 1, true)],
            [source with { Parameters = source.Parameters with { MirrorSubstrate = new(.7, 7) } }]));
    }
}

using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Tests;

public sealed class UserOperandProcessTests
{
    [Fact]
    public void MissingOrInvalidLocalProgramsBecomeMeritFailuresInsteadOfEscapingTheEvaluator()
    {
        var path = Path.Combine(Path.GetTempPath(), $"invalid-operand-{Guid.NewGuid():N}.exe");
        File.WriteAllText(path, "not an executable");
        try
        {
            var runtime = new WorkbenchRuntime(Optic.CreateCookeTriplet()); runtime.BindUserOperandProgram(UserOperandProgramBinding.Create(3, path));
            Assert.NotEmpty(MeritFunctionCatalog.EvaluateAll(runtime.CreateMeritConfigurationContext(), [Row(0)])[0].Error);
            File.Delete(path);
            Assert.NotEmpty(MeritFunctionCatalog.EvaluateAll(runtime.CreateMeritConfigurationContext(), [Row(0)])[0].Error);
        }
        finally { File.Delete(path); }
    }
    internal static UserOperandProgramBinding Program(string mode = "query")
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "OpticalSystemDesign.slnx")))
            root = Path.GetDirectoryName(root.TrimEnd(Path.DirectorySeparatorChar)) ?? throw new DirectoryNotFoundException("Repository root not found.");
        var path = Path.Combine(root, "tools", "OpticalSystemDesign.UserOperandSample", "bin", "Release", "net10.0",
            "OpticalSystemDesign.UserOperandSample" + (OperatingSystem.IsWindows() ? ".exe" : ""));
        return UserOperandProgramBinding.Create(3, path, [mode]);
    }
    private static MeritOperandDefinition Row(int data, params double[] arguments) => new()
    { Type = "UDOC", ZemaxIntegerParameters = [3, data], ZemaxDataParameters = Enumerable.Range(0, 5).Select(index => arguments.ElementAtOrDefault(index)).ToArray(), Target = 0, Weight = 1 };

    [Fact]
    public async Task RealExternalClientQueriesCoreMutatesOnlyItsCopyAndReturnsSparseHighSlots()
    {
        var optic = Optic.CreateCookeTriplet(); var radius = optic.SurfaceGroup.Items[1].Radius; var thickness = optic.SurfaceGroup.Items[1].Thickness;
        var results = await UserOperandProcessHost.ExecuteAsync(Program("mutate"), optic, [1, 2, 3, 4]);
        Assert.Equal(radius * 1.1, results[1], 10); Assert.Equal(radius, results[2], 10); Assert.Equal(10, results[3]); Assert.Equal(thickness + 1, results[1000]);
        Assert.Equal(radius, optic.SurfaceGroup.Items[1].Radius); Assert.Equal(thickness, optic.SurfaceGroup.Items[1].Thickness);
        var expected = optic.Clone(); expected.SurfaceGroup.Items[1].Radius *= 1.1; expected.SurfaceGroup.Items[1].Thickness++;
        expected.SurfaceGroup.Renumber(); var focal = MeritFunctionCatalog.Evaluate(expected, new() { Type = "EFFL", ZemaxIntegerParameters = [0, 1] });
        Assert.True(string.IsNullOrEmpty(focal.Error), focal.Error); Assert.Equal(focal.Value, results[0], 10);
    }

    [Fact]
    public void OrderedSlotsAndFrozenLocalBindingsReachTheActualMeritEvaluator()
    {
        var runtime = new WorkbenchRuntime(Optic.CreateCookeTriplet()); runtime.BindUserOperandProgram(Program());
        var context = runtime.CreateMeritConfigurationContext(); runtime.RemoveUserOperandProgram(3);
        var results = MeritFunctionCatalog.EvaluateAll(context, [Row(0, 1, 2, 3, 4), Row(3), Row(1000)]);
        Assert.All(results, row => Assert.True(string.IsNullOrEmpty(row.Error), row.Error)); Assert.Equal(10, results[1].Value);
        Assert.Equal(runtime.CurrentOptic.SurfaceGroup.Items[1].Thickness, results[2].Value);
        Assert.NotNull(MeritFunctionCatalog.EvaluateAll(runtime.CreateMeritConfigurationContext(), [Row(0)])[0].Error);
        Assert.NotNull(MeritFunctionCatalog.EvaluateAll(context, [Row(1000)])[0].Error);
    }

    [Fact]
    public void NativeExternalMetricDrivesFormalDampedLeastSquares()
    {
        var optic = Optic.CreateCookeTriplet(); optic.SurfaceGroup.Items[1].RadiusVariable = true;
        var row = Row(0); row.Target = 60; optic.MeritFunctionOperands.Add(row);
        var runtime = new WorkbenchRuntime(optic); runtime.BindUserOperandProgram(Program("radius"));
        var result = runtime.OptimizeMarkedVariables("Damped Least Squares", 12);
        Assert.True(result.FinalMerit < result.InitialMerit); Assert.InRange(result.FinalMerit, 0, 1e-8);
        Assert.Equal(60, runtime.CurrentOptic.SurfaceGroup.Items[1].Radius, 4);
    }

    [Theory]
    [InlineData("partial-failure")]
    [InlineData("no-results")]
    [InlineData("recursive")]
    public async Task FailedNativeProgramsNeverPublishPartialOrDefaultResults(string mode)
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => UserOperandProcessHost.ExecuteAsync(Program(mode), Optic.CreateCookeTriplet(), [0, 0, 0, 0]));
        Assert.False(error is OperationCanceledException);
    }

    [Fact]
    public async Task TimeoutCancellationAndChangedProgramIdentityAreControlled()
    {
        var optic = Optic.CreateCookeTriplet();
        var timeout = await Assert.ThrowsAsync<InvalidOperationException>(() => UserOperandProcessHost.ExecuteAsync(Program("hang"), optic, [0, 0, 0, 0], 2000));
        Assert.Contains("timeout", timeout.Message, StringComparison.OrdinalIgnoreCase);
        using var cancellation = new CancellationTokenSource(1500);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => UserOperandProcessHost.ExecuteAsync(Program("hang"), optic, [0, 0, 0, 0], cancellationToken: cancellation.Token));
        await Assert.ThrowsAsync<InvalidOperationException>(() => UserOperandProcessHost.ExecuteAsync(Program() with { Sha256 = new string('0', 64) }, optic, [0, 0, 0, 0]));
    }

    [Fact]
    public async Task ParallelApiSessionsDoNotShareOpticsArgumentsOrResults()
    {
        var tasks = Enumerable.Range(1, 4).Select(async value =>
        {
            var optic = Optic.CreateCookeTriplet(); optic.SurfaceGroup.Items[1].Thickness = value;
            var result = await UserOperandProcessHost.ExecuteAsync(Program(), optic, [value, value, value, value]);
            Assert.Equal(4 * value, result[3]); Assert.Equal(value, result[1000]);
        });
        await Task.WhenAll(tasks);
    }
}

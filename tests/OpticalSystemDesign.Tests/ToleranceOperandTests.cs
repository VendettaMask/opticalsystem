using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class ToleranceOperandTests
{
    [Fact]
    public async Task SavedPlanUsesTheSameUnformattedSensitivityValuesAsTheFormalStudy()
    {
        using var app = WorkbenchApplication.Create("cooke");
        app.Optimization.SetMeritFunction(Enumerable.Range(0, 3).Select(data => new MeritOperandRowDto(data + 1,
            true, "TOLR", 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, "", ZemaxInt1: data, ZemaxInt2: 1,
            ZemaxData1: -2, ZemaxData2: 0, ZemaxData3: 0, ZemaxData4: 0)).ToArray());
        var request = new TolerancingRequestDto(2, .01, .01, 0, 1, 0);
        app.Tolerancing.SaveMeritSettings(1, request);
        var path = Path.Combine(Path.GetTempPath(), $"tolr-{Guid.NewGuid():N}.staropt");
        try
        {
            await app.Documents.SaveAsync(path);
            var optic = (await StarOptProjectStore.LoadAsync(path)).Configurations[0];
            var worker = new WorkbenchRuntime(optic.Clone());
            var formal = worker.RunTolerancing(worker.Surfaces[2], .01, .01, 0, 1, 0).NumericSensitivity!;
            var rows = app.Optimization.GetMeritFunction();
            Assert.All(rows, row => Assert.True(string.IsNullOrEmpty(row.Error), row.Error));
            Assert.Equal(formal.RssEstimatedChange, rows[0].Value, 12);
            Assert.Equal(formal.Nominal, rows[1].Value, 12);
            Assert.Equal(formal.Estimated, rows[2].Value, 12);
            Assert.Equal(rows[0].Value + rows[1].Value, rows[2].Value, 12);
            var before = rows.Select(row => row.Value).ToArray();
            await app.Documents.OpenAsync(path);
            Assert.Equal(before, app.Optimization.GetMeritFunction().Select(row => row.Value));
            var revision = app.Events.Revision;
            app.Tolerancing.SaveMeritSettings(1, request);
            Assert.Equal(revision, app.Events.Revision);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void InvalidFileAndUnsupportedJointModeRemainExplicit()
    {
        using var app = WorkbenchApplication.Create("cooke");
        app.Optimization.SetMeritFunction([new(1, true, "TOLR", 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, "",
            ZemaxInt1: 0, ZemaxInt2: 1, ZemaxData1: -2, ZemaxData2: 0, ZemaxData3: 0, ZemaxData4: 0)]);
        Assert.Contains("Save", Assert.Single(app.Optimization.GetMeritFunction()).Error);
        var request = new TolerancingRequestDto(2, .01, .01, 0, 1, 0);
        Assert.Throws<ArgumentException>(() => app.Tolerancing.SaveMeritSettings(0, request));
        app.Tolerancing.SaveMeritSettings(1, request);
        var row = Assert.Single(app.Optimization.GetMeritFunction());
        app.Optimization.SetMeritFunction([row with { ZemaxData1 = -1 }]);
        Assert.Contains("joint", Assert.Single(app.Optimization.GetMeritFunction()).Error);
        var coreOnly = new MeritOperandDefinition { Type = "TOLR", ZemaxIntegerParameters = [0, 1], ZemaxDataParameters = [-2, 0, 0, 0] };
        Assert.False(string.IsNullOrEmpty(Assert.Single(MeritFunctionCatalog.EvaluateAll(OpticalSystemDesign.Core.Optic.CreateCookeTriplet(), [coreOnly])).Error));
    }

    [Fact]
    public async Task OrdinaryToleranceRunCapturesThePlanAndCanBeUndone()
    {
        using var app = WorkbenchApplication.Create("cooke");
        app.Optimization.SetMeritFunction([new(1, false, "TOLR", 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, "", CompatibilityOnly: true,
            ZemaxInt1: 1, ZemaxInt2: 1, ZemaxData1: -2, ZemaxData2: 0, ZemaxData3: 0, ZemaxData4: 0)]);
        await app.Tolerancing.RunAsync(new(2, .01, .01, 0, 1, 0));
        Assert.False(Assert.Single(app.Optimization.GetMeritFunction()).CompatibilityOnly);
        Assert.True(app.Documents.Undo());
        Assert.True(Assert.Single(app.Optimization.GetMeritFunction()).CompatibilityOnly);
        Assert.True(app.Documents.Redo());
        Assert.False(Assert.Single(app.Optimization.GetMeritFunction()).CompatibilityOnly);
    }
}

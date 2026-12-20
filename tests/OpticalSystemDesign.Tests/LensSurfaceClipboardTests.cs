using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

public sealed class LensSurfaceClipboardTests
{
    [Fact]
    public void PasteKeepsIndependentCopiesAndRebasesPickupsWithoutDuplicatingStop()
    {
        using var app = WorkbenchApplication.Create("cooke");
        var lens = app.Prescription;
        lens.UpdateSurfaceDrawingSettings(1, new SurfaceDrawingOptionsDto(Opacity: 0.7), "#AB12EF");
        lens.SetThicknessSolve(2, new(ThicknessSolveKind.Pickup, 1, 2, 0.5));
        var before = lens.GetSurfaces();
        int count = before.Count - 2;
        lens.CopySurfaces(Enumerable.Range(1, count).Reverse().ToArray(), app.Events.Revision);
        lens.UpdateSurface(before[1] with { Label = "Changed after copying" });
        Assert.Equal(count, lens.PasteSurfaces(1, app.Events.Revision));
        var rows = lens.GetSurfaces();
        Assert.Equal(before.Count + count, rows.Count);
        Assert.Equal(before[1].Label, rows[1].Label);
        Assert.Equal("#AB12EF", rows[1].SurfaceColor);
        Assert.Equal(before[1].Drawing, rows[1].Drawing);
        Assert.Equal("Changed after copying", rows[count + 1].Label);
        Assert.Equal(1, rows[2].ThicknessSolve!.SourceSurface);
        Assert.Equal(count + 1, rows[count + 2].ThicknessSolve!.SourceSurface);
        Assert.Equal(before.Single(r => r.IsStop).Number + count, rows.Single(r => r.IsStop).Number);
        Assert.True(app.Documents.Undo());
        Assert.Equal(before.Count, lens.GetSurfaces().Count);
        Assert.True(app.Documents.Redo());
        Assert.Equal(rows.Count, lens.GetSurfaces().Count);
        lens.PasteSurfaces(rows.Count - 1, app.Events.Revision);
        Assert.Equal(rows.Count - 1, lens.GetSurfaces()[rows.Count].ThicknessSolve!.SourceSurface);
    }

    [Fact]
    public void PasteChangesAllConfigurationsAndRejectsStaleOrInvalidSelections()
    {
        using var app = WorkbenchApplication.Create("cooke");
        var lens = app.Prescription;
        app.MultiConfiguration.Add();
        var revision = app.Events.Revision;
        var before = lens.GetSurfaces();
        Assert.Throws<ArgumentException>(() => lens.CopySurfaces([0], revision));
        Assert.Throws<ArgumentException>(() => lens.CopySurfaces([before.Count - 1], revision));
        Assert.Equal(0, lens.CopiedSurfaceCount);
        lens.CopySurfaces([1], revision);
        Assert.Equal(1, lens.PasteSurfaces(2, revision));
        Assert.Throws<InvalidOperationException>(() => lens.PasteSurfaces(2, revision));
        Assert.Throws<InvalidOperationException>(() => lens.CopySurfaces([2], revision));
        foreach (int index in new[] { 0, 1 })
        {
            app.MultiConfiguration.Activate(index);
            var after = lens.GetSurfaces();
            Assert.Equal(before.Count + 1, after.Count);
            Assert.Equal(before[1].Radius, after[2].Radius);
        }
    }
}

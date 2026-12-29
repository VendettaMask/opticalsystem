using System.Collections.ObjectModel;
using System.Reflection;
using OpticalSystemDesign.App.Panels;
using OpticalSystemDesign.App.Theming;
using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.FileIO;
using Kind = OpticalSystemDesign.Application.Contracts.ToleranceOperandKind;

namespace OpticalSystemDesign.Tests;

[Collection(HeadlessAvaloniaCollection.Name)]
public sealed class ToleranceSurfaceReferenceTests
{
    [Fact]
    public async Task ImportedTableFollowsPhysicalFacesThroughEditsUndoAndStarOpt()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        var original = app.Tolerancing.GetImportedOperands();
        var keys = app.Tolerancing.GetSurfaceKeys();
        Assert.Equal(1, app.Prescription.InsertSurface(1, false));
        var shifted = app.Tolerancing.GetImportedOperands();
        Assert.Equal(50, shifted.Count);
        foreach (var (a,b) in original.Zip(shifted))
        {
            if (a.Kind == Kind.TestWavelength) Assert.Equal(a, b);
            else Assert.Equal(a with
            {
                SurfaceNumber = a.SurfaceNumber + 1,
                EndSurfaceNumber = a.EndSurfaceNumber < 0 ? -1 : a.EndSurfaceNumber + 1
            }, b);
        }
        Assert.Equal(keys[1], app.Tolerancing.GetSurfaceKeys()[2]);
        Assert.True(app.Documents.Undo());
        Assert.Equal(original, app.Tolerancing.GetImportedOperands());
        Assert.Equal(keys, app.Tolerancing.GetSurfaceKeys());
        Assert.True(app.Documents.Redo());
        Assert.Equal(shifted, app.Tolerancing.GetImportedOperands());
        app.Prescription.RemoveSurface(1);
        Assert.Equal(original, app.Tolerancing.GetImportedOperands());
        app.Prescription.RemoveSurface(2);
        var deleted = app.Tolerancing.GetImportedOperands();
        Assert.Equal(original.Count, deleted.Count);
        Assert.Contains(deleted, r => r.Kind == Kind.Unmapped && !r.Enabled && r.Comment.Contains("TOL TTHI"));
        Assert.False(app.Tolerancing.ValidateOperands(deleted).IsValid);
        Assert.True(app.Documents.Undo());
        Assert.Equal(original, app.Tolerancing.GetImportedOperands());
        Assert.True(app.Documents.Redo());
        var path = files.Path("removed.staropt");
        await app.Documents.SaveAsync(path);
        await app.Documents.OpenAsync(path);
        Assert.Equal(deleted, app.Tolerancing.GetImportedOperands());
        Assert.False(app.Tolerancing.ValidateOperands(app.Tolerancing.GetImportedOperands()).IsValid);
    }

    [Fact]
    public void OnlySurfaceSlotsMoveIncludingTheRollPivotAndRealAdjustmentGap()
    {
        var source = File.ReadAllText(ZmxToleranceImportTests.Manufacturing);
        var optic = new ZemaxZmxImporter().Import(source[..source.IndexOf("TOL COMP", StringComparison.Ordinal)] + """
            TOL SEED 5 0 0 0 0
            TOL MPVT 3 0 0 0 0
            TOL TRLY 1 2 -.001 .001 2
            TOL TTHI 2 -1 -.001 .001 0
            TOL TEZI 3 45 -.0001 .0001 2
            TOL ISOA 3 2 -.1 .1 0
            TOL TTHI 1 4 -.001 .001 0
            TOL TTHI 1 99 -.001 .001 0
            """);
        var original = optic.ImportedTolerances;
        Assert.All(original.Take(7), r => Assert.Null(r.UnmappedSource));
        Assert.NotNull(original[^1].UnmappedSource);
        var inserted = optic.SurfaceGroup.InsertCoordinateBreak(2);
        var rows = optic.ImportedTolerances;
        Assert.Equal(original[0], rows[0]);
        Assert.Equal(original[1], rows[1]);
        Assert.Equal(original[2] with { Second = 3, Third = 3 }, rows[2]);
        Assert.Equal(original[3] with { First = 3, Second = -1 }, rows[3]);
        Assert.Equal(original[4] with { First = 4 }, rows[4]);
        Assert.Equal(original[5] with { First = 4 }, rows[5]);
        Assert.Equal(original[6] with { Second = 5 }, rows[6]);
        Assert.Equal(original[7], rows[7]);
        optic.SurfaceGroup.Remove(inserted);
        Assert.Equal(original, optic.ImportedTolerances);
    }

    [Fact]
    public async Task LiveEditedTableSurvivesPasteDeletionUndoAndReplacementAtSameIndex()
    {
        using var app = WorkbenchApplication.Create("blank");
        await app.Documents.OpenAsync(ZmxToleranceImportTests.Manufacturing);
        using var session = SafeHeadlessUnitTestSession.StartNew(typeof(MtfTolerancingPanelTests));
        await session.Dispatch(() =>
        {
            ThemeApplicationService.Apply(global::Avalonia.Application.Current!, "Light");
            using var panel = new TolerancingPanel(app.Documents, app.Prescription, app.Tolerancing, app.Events);
            var rows = (ObservableCollection<ToleranceOperandEditorRow>)typeof(TolerancingPanel)
                .GetField("_operands", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(panel)!;
            app.Prescription.InsertSurface(1, false);
            Assert.Equal(6, rows[0].SurfaceNumber);
            Assert.False(panel.HasUnsavedChanges);
            Assert.True(app.Documents.Undo());
            Assert.Equal(5, rows[0].SurfaceNumber);
            rows.Clear();
            var roll = new ToleranceOperandEditorRow(new(1, true, Kind.RollY, 1, -.1, .1, EndSurfaceNumber: 2, ParameterIndex: 2));
            rows.Add(roll);
            rows.Add(new ToleranceOperandEditorRow(new(2, true, Kind.Thickness, 1, -.01, .01, EndSurfaceNumber: 2)));
            app.Prescription.CopySurfaces([1, 2], app.Events.Revision);
            Assert.Equal(2, app.Prescription.PasteSurfaces(1, app.Events.Revision));
            Assert.Equal((3, 4, 4), (roll.SurfaceNumber, roll.EndSurfaceNumber, roll.ParameterIndex));
            Assert.Equal(4, rows[1].EndSurfaceNumber);
            app.Prescription.RemoveSurface(4);
            Assert.True(roll.EndSurfaceNumber < -1);
            Assert.True(rows[1].EndSurfaceNumber < -1);
            Assert.False(app.Tolerancing.ValidateOperands([rows[1].ToDto()]).IsValid);
            app.Prescription.InsertSurface(4, false);
            Assert.True(roll.ParameterIndex < -1);
            Assert.True(app.Documents.Undo());
            Assert.True(app.Documents.Undo());
            Assert.Equal((3, 4, 4), (roll.SurfaceNumber, roll.EndSurfaceNumber, roll.ParameterIndex));
            Assert.True(app.Documents.Undo());
            Assert.Equal((1, 2, 2), (roll.SurfaceNumber, roll.EndSurfaceNumber, roll.ParameterIndex));
            app.Prescription.InsertCoordinateBreak(1, false, app.Events.Revision);
            Assert.Equal((2, 3, 3), (roll.SurfaceNumber, roll.EndSurfaceNumber, roll.ParameterIndex));
        }, CancellationToken.None);
    }
}

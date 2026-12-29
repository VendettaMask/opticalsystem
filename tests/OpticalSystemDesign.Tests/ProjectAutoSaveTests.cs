using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Services;

namespace OpticalSystemDesign.Tests;

public sealed class ProjectAutoSaveTests
{
    [Fact]
    public async Task ChangedCopiesReopenAfterExitWithoutOverwritingTheProjectOrClearingDirtyState()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var original = files.Path("Lens.staropt");
        var folder = files.Path("工程自动保存");
        var other = files.Path("another");
        using var app = WorkbenchApplication.Create("cooke");
        await app.Documents.SaveAsync(original);
        var originalBytes = await File.ReadAllBytesAsync(original);
        var writer = new ProjectAutoSave(app.Documents);
        Assert.Null(await writer.SaveIfChangedAsync(folder));
        Assert.False(Directory.Exists(folder));
        void Edit(int radius) => app.Prescription.UpdateSurface(app.Prescription.GetSurfaces()[1] with { Radius = radius });
        Edit(85);
        var dirty = app.Documents.GetRecoveryState();
        var path = Assert.IsType<string>(await writer.SaveIfChangedAsync(folder));
        Assert.Equal(folder, Path.GetDirectoryName(path));
        Assert.Equal(".staropt", Path.GetExtension(path));
        Assert.Equal(dirty, app.Documents.GetRecoveryState());
        Assert.Null(await writer.SaveIfChangedAsync(folder));
        Assert.Single(Directory.GetFiles(folder));
        Edit(86);
        var next = Assert.IsType<string>(await writer.SaveIfChangedAsync(folder));
        Assert.NotEqual(path, next);
        Assert.Equal(2, Directory.GetFiles(folder).Length);
        Assert.Equal(other, Path.GetDirectoryName(await writer.SaveIfChangedAsync(other)));
        Assert.Equal(originalBytes, await File.ReadAllBytesAsync(original));
        Assert.Equal(original, app.Documents.CurrentPath);
        using var reader = WorkbenchApplication.Create();
        await reader.Documents.OpenAsync(path);
        Assert.Equal(85, reader.Prescription.GetSurfaces()[1].Radius);
        await reader.Documents.OpenAsync(next);
        Assert.Equal(86, reader.Prescription.GetSurfaces()[1].Radius);
    }

    [Fact]
    public async Task UntitledNonSequentialCopySurvivesCleanShutdownAndKeepsItsScene()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        string path;
        using (var app = WorkbenchApplication.Create())
        {
            app.Modes.SwitchTo(OpticalWorkbenchMode.NonSequential);
            app.NonSequential.AddObject(NonSequentialObjectKind.SourceRay);
            await using var recovery = new DocumentRecoveryStore(app.Documents, files.Path("recovery"));
            Assert.True(await recovery.CheckpointAsync());
            path = Assert.IsType<string>(await new ProjectAutoSave(app.Documents).SaveIfChangedAsync(files.Path("copies")));
            Assert.Null(app.Documents.CurrentPath);
            await recovery.StopAsync(cleanExit: true);
        }
        using var reader = WorkbenchApplication.Create();
        await reader.Documents.OpenAsync(path);
        Assert.True(reader.Documents.GetSnapshot().NonSequential.HasScene);
    }

    [Fact]
    public async Task FailedOrCancelledWriteDoesNotConsumeAnUnsavedRevision()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("cooke");
        var writer = new ProjectAutoSave(app.Documents);
        var folder = files.Path("saved");
        app.Prescription.UpdateSurface(app.Prescription.GetSurfaces()[1] with { Radius = 87 });
        await File.WriteAllTextAsync(folder, "not a directory");
        await Assert.ThrowsAnyAsync<IOException>(() => writer.SaveIfChangedAsync(folder));
        Assert.Equal("not a directory", await File.ReadAllTextAsync(folder));
        File.Delete(folder);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            writer.SaveIfChangedAsync(folder, new CancellationToken(canceled: true)));
        Assert.NotNull(await writer.SaveIfChangedAsync(folder));
        Assert.Single(Directory.GetFiles(folder));
    }

    [Fact]
    public void PreferencesDefaultToTwoHoursAndRoundTripCustomValues()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        var path = files.Path("prefs.json");
        File.WriteAllText(path, "{}");
        var settings = AppSettings.Load(path);
        Assert.Equal(120, settings.AutoSaveIntervalMinutes);
        Assert.Equal(ProjectAutoSave.DefaultDirectory, settings.AutoSaveDirectory);
        settings.AutoSaveDirectory = files.Path("copy");
        settings.AutoSaveIntervalMinutes = 35;
        settings.Save(path);
        Assert.Equal(settings.AutoSaveDirectory, AppSettings.Load(path).AutoSaveDirectory);
        Assert.Equal(35, AppSettings.Load(path).AutoSaveIntervalMinutes);
        File.WriteAllText(path, """{"AutoSaveIntervalMinutes":0,"AutoSaveDirectory":"../relative"}""");
        Assert.Equal(120, AppSettings.Load(path).AutoSaveIntervalMinutes);
        Assert.Equal(ProjectAutoSave.DefaultDirectory, AppSettings.Load(path).AutoSaveDirectory);
    }
}

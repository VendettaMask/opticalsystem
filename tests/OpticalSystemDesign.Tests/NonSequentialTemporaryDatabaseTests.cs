using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core.NonSequential;
using SourceKind = OpticalSystemDesign.Application.Contracts.NonSequentialObjectKind;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialTemporaryDatabaseTests
{
    [Fact]
    public async Task SelectingSamePublishedFileKeepsOwnershipUntilAllReadersFinish()
    {
        using var app = WorkbenchApplication.Create("blank");
        app.NonSequential.AddObject(SourceKind.SourceRay);
        var trace = await app.NonSequentialAnalysis.TraceAsync(new());
        var path = Assert.IsType<string>(trace.RayDatabasePath);
        app.NonSequentialAnalysis.OpenRayDatabase(path);
        Assert.True(app.NonSequentialAnalysis.GetCurrentSession()!.IsTemporaryDatabase);
        using (var read = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        using (var reader = new NonSequentialRayDatabaseReader(read))
        {
            await app.NonSequentialAnalysis.ClearDetectorsAsync();
            Assert.Single(reader.ReadBranches());
        }
        Assert.False(File.Exists(path));
    }

    [Fact]
    public async Task ReplacedFileAtFormerManagedPathIsNeverRemovedOnDispose()
    {
        using var app = WorkbenchApplication.Create("blank");
        app.NonSequential.AddObject(SourceKind.SourceRay);
        var trace = await app.NonSequentialAnalysis.TraceAsync(new());
        var path = Assert.IsType<string>(trace.RayDatabasePath);
        try
        {
            var bytes = File.ReadAllBytes(path);
            bytes[20] ^= 1;
            var modified = File.GetLastWriteTimeUtc(path);
            File.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, modified);
            app.Dispose();
            Assert.Equal(bytes, File.ReadAllBytes(path));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task CorruptStagingFileCannotReplaceValidResultOrTriggerPublication()
    {
        using var files = new CameraSensorFileTests.TemporaryFiles();
        using var app = WorkbenchApplication.Create("blank");
        app.NonSequential.AddObject(SourceKind.SourceRay);
        await app.NonSequentialAnalysis.TraceAsync(new());
        var live = app.NonSequentialAnalysis.GetCurrentSession()!;
        var staged = files.Path("incomplete.starrdb");
        File.WriteAllBytes(staged, new byte[100]);
        using var target = new NonSequentialAnalysisSession(app.Events);
        var called = false;
        Assert.Throws<InvalidDataException>(() => target.TryPublish(live, true, target.PublicationGeneration,
            () => called = true, stagedPath: staged));
        Assert.False(called);
        Assert.True(File.Exists(live.RayDatabasePath));
    }
}

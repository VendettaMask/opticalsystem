using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Serialization;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialSourcePreviewTests
{
    [Theory]
    [InlineData("Geometry Creation/Array Example 2-  an array of GRIN lenses.ZMX",true)]
    [InlineData("Geometry Creation/Array Example 3-  an array of Boolean objects.ZMX",false)]
    public async Task UnsupportedDependentScenesOpenWithoutDroppingSourceRecordsOrEnablingPropagation(string relative,bool retainsArray)
    {
        var path=Path.Combine(AppContext.BaseDirectory,"Examples","NonSequential",relative);
        var import=ZemaxNonSequentialReader.Read(path);Assert.False(import.CanApply);var doc=import.OpenDocument();
        Assert.Equal(import.OriginalFileBase64,doc.ZemaxSource!.OriginalFileBase64);Assert.Equal(import.Objects.Count,doc.ZemaxSource.Design.Objects.Count);
        if(retainsArray)Assert.Contains(doc.Objects,o=>o.Parameters is LensArrayParameters);
        Assert.Throws<NotSupportedException>(()=>new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials));
        using var files=new CameraSensorFileTests.TemporaryFiles();var native=files.Path("source.staropt");
        await StarOptProjectStore.SaveAsync(new([Optic.CreateBlank()],0,NonSequentialDocument:doc),native);
        var reopened=(await StarOptProjectStore.LoadAsync(native)).NonSequentialDocument!;
        Assert.Equal(import.OriginalFileBase64,reopened.ZemaxSource!.OriginalFileBase64);
        Assert.Equal(doc.Objects.Select(o=>o.Id),reopened.Objects.Select(o=>o.Id));
        Assert.Throws<NotSupportedException>(()=>new NonSequentialDocumentTracer().Trace(reopened,Optic.CreateBlank().Materials));
    }
}

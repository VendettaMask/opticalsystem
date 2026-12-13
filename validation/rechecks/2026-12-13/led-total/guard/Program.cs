using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.NonSequential;



var check=new NonSequentialConicRimTests();
check.InteriorRayFindsRecordedCapExitCloseToEquator(1.4322337336469486, 1.3959607917858172, 3.0000006529329633,
        .7663262523089027, .627151596287356, .13937342033692324);
check.InteriorRayFindsRecordedCapExitCloseToEquator(1.7444519793474806, .9782061601470563, 3.0000010044668124,
        .6885824434497598, .42025660042239876, .5909641345920805);
check.OppositeSheetInsideTheBarrelIsNotAnOpticalFace(-2, 0, 2, 2.99);
check.OppositeSheetInsideTheBarrelIsNotAnOpticalFace(-4, 3, 2, 3.99);
Console.WriteLine("4 assertions groups passed");
static class Assert
{
    public static void NotNull([System.Diagnostics.CodeAnalysis.NotNull]object? o){ArgumentNullException.ThrowIfNull(o);}
    public static void False(bool value){if(value)throw new Exception("true");}
    public static void InRange(double v,double lo,double hi){if(!(v>=lo&&v<=hi))throw new Exception("outside "+v);}
    public static void Equal(double left,double right,int digits=14){if(Math.Round(left,digits)!=Math.Round(right,digits))throw new Exception("not equal "+left+" "+right);}
}
public sealed class NonSequentialConicRimTests
{
    private static NonSequentialDocument Lens(double radius, double conic = 0, double clear = 2)
    {
        var lens = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.StandardLens) with
        {
            Parameters = new StandardLensParameters(0, radius, 0, conic, 5, clear, "BK7")
        };
        return new("rim", [new("green", 570, 1, true)], [lens]);
    }


    
    
    public void InteriorRayFindsRecordedCapExitCloseToEquator(double x, double y, double z, double l, double m, double n)
    {
        var end = new Vector3D(x, y, z);
        var direction = new Vector3D(l, m, n);
        var scene = NonSequentialDocumentTracer.CompileIntersections(Lens(-2));
        var hit = scene.Intersect(new(end - .1 * direction, direction, 570));
        Assert.NotNull(hit);
        Assert.Equal(2, hit.FaceNumber);
        Assert.False(hit.Entering);
        Assert.InRange((hit.Position - end).Length, 0, 1e-12);
        Assert.InRange((hit.Normal - (end - new Vector3D(0, 0, 3)) / 2).Length, 0, 1e-12);
    }


    
    
    public void OppositeSheetInsideTheBarrelIsNotAnOpticalFace(double radius, double conic, double clear, double z)
    {
        var scene = NonSequentialDocumentTracer.CompileIntersections(Lens(radius, conic, clear));
        var hit = scene.Intersect(new(new(0, 0, z), new(1, 0, 0), 570));
        Assert.NotNull(hit);
        Assert.Equal(3, hit.FaceNumber);
        Assert.Equal(clear, hit.Position.X, 12);
    }
}

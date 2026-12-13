using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Tests;

public sealed class NonSequentialFreeformZTests
{
    static NonSequentialObjectDefinition Revolved(params double[] radii) =>
        NonSequentialObjectDefinition.Create(NonSequentialObjectKind.FreeformZ) with
        {
            Parameters = new FreeformZParameters(radii.Select((r,i) => new FreeformZPoint(i,r)).ToArray())
        };

    static NonSequentialDocument Document(params NonSequentialObjectDefinition[] objects) =>
        new("Freeform", [new("green",550,1,true)], objects);

    [Theory]
    [InlineData(0, -1, 0, 1, 1, 1, true)]
    [InlineData(0, 5, 0, -1, 1, 2, true)]
    [InlineData(3, 2, -1, 0, 1, 0, true)]
    [InlineData(0, 2, 1, 0, 2, 0, false)]
    public void FacesAndTravelFromBothSides(double x,double z,double l,double n,double length,int face,bool entering)
    {
        var scene = NonSequentialDocumentTracer.CompileIntersections(Document(Revolved(2,2,2,2,2)));
        var hit=scene.Intersect(new(new(x,0,z),new(l,0,n),550));
        Assert.NotNull(hit);
        Assert.Equal(face,hit.FaceNumber);
        Assert.Equal(length,hit.DistanceMillimeters,12);
        Assert.Equal(entering,hit.Entering);
        Assert.True(hit.IsSolid);
    }

    [Fact]
    public void IrregularKnotsAndInflectionAreEvaluatedOnTheCubicNotTheDisplayMesh()
    {
        var pts=new FreeformZPoint[]{new(0,2.9),new(2,4),new(4,4.8),new(6,2.7),new(7,1.5)};
        var obj=Revolved(1,1,1,1,1) with { Parameters=new FreeformZParameters(pts) };
        pts[1]=new(2,77);
        var scene=NonSequentialDocumentTracer.CompileIntersections(Document(obj));
        const double z=1.046;
        var hit=scene.Intersect(new(new(8,0,z),new(-1,0,0),550));
        Assert.NotNull(hit);
        // Natural spline of the five tabulated values on the first interval.
        Assert.Equal(2.9+z*(20d/41+51d/3280*z*z),hit.Position.X,11);
        Assert.Equal(-(20d/41+153d/3280*z*z),hit.Normal.Z/hit.Normal.X,11);
    }

    [Fact]
    public void SeveralSideCrossingsAndAReversedRaySelectTheFirstForwardRoot()
    {
        var scene=NonSequentialDocumentTracer.CompileIntersections(Document(Revolved(1,3,1,3,1)));
        var a=scene.Intersect(new(new(2,0,-1),new(0,0,1),550))!;
        var b=scene.Intersect(new(new(2,0,5),new(0,0,-1),550))!;
        Assert.InRange(a.Position.Z,0.1,0.9);
        Assert.Equal(4,a.Position.Z+b.Position.Z,12);
        Assert.True(a.Entering&&b.Entering);
        Assert.Equal(0,a.FaceNumber);
    }

    [Fact]
    public void SharedEntranceCapThenLeavingInnerVolumeRestoresOuterMaterial()
    {
        var outer=Revolved(4,4,4,4,4);
        var inner=Revolved(1,1,1,1,1) with
        {
            Parameters=new FreeformZParameters([new(0,1),new(.5,1),new(1,1),new(1.5,1),new(2,1)],material:"Air")
        };
        var doc=Document(outer,inner);
        var run=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials,
            new(DirectRay:new(new(0,0,-1),new(0,0,1),550),SplitFresnelRays:false));
        var segments=Assert.Single(run.Branches).Segments;
        Assert.Equal(new[]{inner.Id,inner.Id,outer.Id},segments.Select(v=>v.ObjectId!.Value));
        Assert.InRange(segments[^1].CumulativeOpticalPathLength,6.02,6.06);
    }

    static NonSequentialObjectDefinition Volume(double z, double depth, string material) =>
        Revolved(3,3,3,3,3) with
        {
            LocalCoordinateSystem = new(new(0,0,z)),
            Parameters = new FreeformZParameters(
                Enumerable.Range(0,5).Select(i => new FreeformZPoint(depth*i/4,3)).ToArray(),material:material)
        };

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 4)]
    [InlineData(true, 1)]
    public void CoveredBoundaryTransmitsToInterveningDetectorInEitherDirection(bool reverse, double angle)
    {
        var covered = Volume(reverse ? 2 : 0, reverse ? 3 : 2, "N-BK7");
        var active = Volume(0, 5, "Air");
        var detector = NonSequentialObjectDefinition.Create(NonSequentialObjectKind.DetectorRectangle) with
        {
            LocalCoordinateSystem = new(new(0,0,reverse ? 1 : 3)),
            Parameters = new DetectorRectangleParameters(10,10,20,20,FrontOnly:false)
        };
        var doc = Document(covered,active,detector);
        var rad = angle*Math.PI/180;
        var run = new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials,
            new(DirectRay:new(new(.2,0,reverse ? 6 : -1),new(Math.Sin(rad),0,(reverse ? -1 : 1)*Math.Cos(rad)),550),
                SplitFresnelRays:false));
        var branch = Assert.Single(run.Branches);
        Assert.Equal(NonSequentialTerminationReason.DetectorHit,branch.TerminationReason);
        Assert.Equal(new[]{active.Id,covered.Id,detector.Id},branch.Segments.Select(s=>s.ObjectId!.Value));
        var distance = reverse ? 5d : 4d;
        Assert.Equal(.2+distance*Math.Tan(rad),branch.Segments[^1].End.X,11);
        Assert.Equal(distance/Math.Cos(rad),branch.Segments[^1].CumulativeOpticalPathLength,11);
        Assert.Equal(1,branch.Segments[^1].Intensity,12);
    }

    [Fact]
    public void ThirdBoundaryUsesTheHighestPrioritySurvivingMaterial()
    {
        var first = Volume(0,4,"N-BK7");
        var second = Volume(0,5,"SF11");
        var third = Volume(.5,1,"Air");
        var materials = Optic.CreateBlank().Materials;
        var run = new NonSequentialDocumentTracer().Trace(Document(first,second,third),materials,
            new(DirectRay:new(new(.2,0,-1),new(0,0,1),550),SplitFresnelRays:false));
        var segments = Assert.Single(run.Branches).Segments;
        Assert.Equal(new[]{second.Id,third.Id,third.Id,first.Id,second.Id},segments.Select(s=>s.ObjectId!.Value));
        Assert.Equal(2+4*materials.Resolve("SF11").RefractiveIndex(550),segments[^1].CumulativeOpticalPathLength,11);
    }

    [Fact]
    public void LaunchInOverlappingProfilesUsesTheSameMaterialInBothDirections()
    {
        var covered = Volume(0,2,"SF11");
        var active = Volume(0,5,"N-BK7");
        var materials = Optic.CreateBlank().Materials;
        foreach (var direction in new[]{-1,1})
        {
            var run = new NonSequentialDocumentTracer().Trace(Document(covered,active),materials,
                new(DirectRay:new(new(.2,0,1),new(0,0,direction),550),SplitFresnelRays:false));
            var segments = Assert.Single(run.Branches).Segments;
            Assert.Equal((direction>0 ? 4 : 1)*materials.Resolve("N-BK7").RefractiveIndex(550),
                segments[^1].CumulativeOpticalPathLength,11);
        }
    }

    [Fact]
    public void ArrayAndAnalysisBudgetArePerCell()
    {
        var read=ZemaxNonSequentialReader.Read(Path.Combine(AppContext.BaseDirectory,"Examples","NonSequential","Colorimetry",
            "Example 4 An Array of White LEDs Illuminates a Wineglass.ZMX"));
        Assert.True(read.CanApply);
        var scene=read.OpenDocument();
        Assert.Equal(27100000,NonSequentialDocumentTracer.SourceRayCount(scene));
        Assert.Equal(27100000,scene.TraceSettings.MaximumTotalSourceRays);
        var run=new NonSequentialDocumentTracer().Trace(scene,Optic.CreateBlank().Materials,new(NonSequentialTracePurpose.Layout));
        Assert.Equal(271,run.TotalBranchCount);
        Assert.Equal(271,run.EnergyBalance.SourcePowerWatts,12);
        Assert.Equal(271,run.Branches.Select(b=>b.Segments.First().Start).Distinct().Count());
    }

    [Fact]
    public void SmallBranchPowerSurvivesRepeatedAccumulation()
    {
        var source=NonSequentialObjectDefinition.Create(NonSequentialObjectKind.SourceRay) with
        {
            Parameters=new SourceRayParameters(1,1,new(0,0,0),new(0,0,1),AnalysisRayCount:100000)
        };
        var doc=Document(source,Revolved(2,2,2,2,2) with
        {
            Parameters=new FreeformZParameters([new(0,2),new(1,2),new(2,2),new(3,2),new(4,2)],behavior:NonSequentialSurfaceBehavior.Absorbing)
        });
        var run=new NonSequentialDocumentTracer().Trace(doc,Optic.CreateBlank().Materials,new(OutputMode:NonSequentialTraceOutputMode.SummaryOnly));
        Assert.Equal(1,run.EnergyBalance.SourcePowerWatts,14);
        Assert.Equal(1,run.EnergyBalance.AbsorbedPowerWatts,14);
    }

    [Fact]
    public void InvalidKnotsAndZeroRadiusSurfaceCannotEnterATrace()
    {
        Assert.Throws<InvalidDataException>(()=>Revolved(0,0,0,0,0));
        Assert.Throws<InvalidDataException>(()=>new FreeformZParameters([new(0,2),new(1,3),new(1,4),new(2,5),new(3,6)]));
    }
}

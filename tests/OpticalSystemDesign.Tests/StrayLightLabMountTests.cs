using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.App.Services;
using OpticalSystemDesign.Application.Runtime;
using System.Text.Json;
using OpticalSystemDesign.Core.NonSequential;
using OpticalSystemDesign.StrayLight;

namespace OpticalSystemDesign.Tests;

public sealed class StrayLightLabMountTests
{
    [Fact]
    public void RearSeatStopsAtGlassAndEveryBlankHasTwoContactCirclesAndARadialDatum()
    {
        var optic=Optic.CreateCookeTriplet();
        var original=optic.SurfaceGroup.Items.Select(s=>(s.MechanicalSemiDiameter,s.PhysicalAperture)).ToArray();
        var model=new Housing(optic,new());
        Assert.Equal(original,optic.SurfaceGroup.Items.Select(s=>(s.MechanicalSemiDiameter,s.PhysicalAperture)).ToArray());
        var barrel=Assert.Single(model.Parts,p=>p.Kind==PartKind.Barrel);
        Assert.InRange(barrel.Z1-model.Assembly.MaximumZ,0,2);
        Assert.DoesNotContain(model.Parts,p=>p.Kind is PartKind.Baffle or PartKind.Hood);
        Assert.Equal(2,model.Parts.Count(p=>p.Kind==PartKind.Spacer));
        Assert.Equal("S3–S4",Assert.Single(model.Parts,p=>p.Kind==PartKind.Sleeve).Support);
        Assert.Equal(3,model.Mounts.Count);
        double upstream=double.PositiveInfinity;
        foreach(var m in model.Mounts)
        {
            Assert.True(m.Bore<=upstream && m.Bore>=m.Radius+model.Settings.Clearance);
            upstream=m.Bore;
            Assert.True(m.EdgeThickness>=.2);
            foreach(var seat in new[]{m.Front,m.Back})
            {
                var f=model.Assembly.Interfaces[seat.Surface-1];
                Assert.Equal(m.Radius,f.MechanicalSemiDiameterMillimeters,10);
                Assert.NotNull(f.Aperture);
                Assert.True(seat.Radius>f.SemiDiameterMillimeters && seat.Radius<m.Radius);
                var p=model.Assembly.EvaluateSurfacePoint(seat.Surface-1,seat.Radius/m.Radius,0);
                Assert.Equal(p.Z,seat.Z,9);
                Assert.Single(model.Parts,p=>p.Profile.Contains((seat.Z,seat.Radius)));
            }
        }
        // Changing either the detector diagonal or the last air gap cannot change a mount.
        optic.SurfaceGroup.Items[^1].SemiDiameter=42;
        optic.SurfaceGroup.Items[^2].Thickness+=70;
        optic.SurfaceGroup.Renumber();
        var other=new Housing(optic,new());
        Assert.NotEqual(model.SensorWidth,other.SensorWidth);
        Assert.NotEqual(model.SensorZ,other.SensorZ);
        Assert.Equal(model.Parts.SelectMany(p=>p.Profile).ToArray(),other.Parts.SelectMany(p=>p.Profile).ToArray());
    }

    [Theory]
    [InlineData(0,Loading.Auto)]
    [InlineData(20,Loading.Front)]
    [InlineData(0,Loading.Rear)]
    [InlineData(20,Loading.Both)]
    public void MeridiansDoNotOverlapEachOtherOrGlass(double hood,Loading loading)
    {
        var model=new Housing(Optic.CreateCookeTriplet(),new(Hood:hood,Loading:loading));
        if(loading==Loading.Front) Assert.Equal(3,model.FrontCount);
        if(loading==Loading.Rear) Assert.Equal(0,model.FrontCount);
        if(loading==Loading.Both) Assert.InRange(model.FrontCount,1,2);
        Assert.Equal(model.FrontCount>0,model.Parts.Any(p=>p.Kind==PartKind.Retainer));
        Assert.Equal(model.FrontCount<3,model.Parts.Any(p=>p.Kind==PartKind.RearRetainer));
        Assert.Equal(loading==Loading.Both,model.Gaps.Any(g=>g.Integral));
        Assert.Equal(3,model.InsertionOrder.Distinct().Count());
        foreach(int k in model.InsertionOrder)
        {
            var path=k<model.FrontCount?model.Mounts.Take(k+1):model.Mounts.Skip(k);
            Assert.All(path,p=>Assert.True(p.Bore>=model.Mounts[k].Radius+model.Settings.Clearance-1e-9));
        }
        foreach(var gap in model.Gaps)
        {
            Assert.Equal(gap.ContactDistance,gap.FrontRelief+gap.Web+gap.RearRelief,9);
            Assert.True(gap.Web>=gap.MinimumWeb-1e-9);
        }
        foreach(var p in model.Parts)
        {
            Assert.Equal(p.Profile[0],p.Profile[^1]);
            Assert.True(p.Profile.Zip(p.Profile.Skip(1)).Sum(t=>t.First.Z*t.Second.R-t.First.R*t.Second.Z)>0);
        }
        // Slice every part radially, including the narrow lands and the change of bore.
        for(double r=.003;r<model.Parts.Max(p=>p.MaxRadius);r+=.007)
        {
            var spans=new List<(double A,double B,string Id)>();
            foreach(var p in model.Parts)
            {
                var hits=p.Profile.Zip(p.Profile.Skip(1)).Where(t=>(t.First.R>r)!=(t.Second.R>r))
                    .Select(t=>t.First.Z+(t.Second.Z-t.First.Z)*(r-t.First.R)/(t.Second.R-t.First.R)).Order().ToArray();
                Assert.Equal(0,hits.Length%2);
                for(int i=0;i<hits.Length;i+=2) spans.Add((hits[i],hits[i+1],p.Id));
            }
            foreach(var m in model.Mounts.Where(m=>m.Radius>r))
            {
                double At(Seat seat)=>model.Section.EvaluateSurfacePoint(seat.Surface-1,r/m.Radius,0).Z;
                spans.Add((At(m.Front),At(m.Back),m.Span));
            }
            var ordered=spans.OrderBy(t=>t.A).ToArray();
            foreach(var (a,b) in ordered.Zip(ordered.Skip(1)))
                Assert.True(a.B<=b.A+1e-9,$"r={r}: {a} overlaps {b}");
        }
    }

    [Fact]
    public void RefitIsOptInAndCannotOverrideAStopOrAnExplicitMask()
    {
        var lens=Optic.CreateCookeTriplet();
        var first=lens.SurfaceGroup.Items[1];
        first.SemiDiameter=30;
        Assert.Throws<InvalidDataException>(()=>new Housing(lens,new()));
        var m=new Housing(lens,new(FitUnmasked:true));
        Assert.True(m.Refit && m.BundleComplete);
        Assert.Equal(30,first.SemiDiameter);
        Assert.Equal(m.RayRadii[1]+m.Settings.Margin,m.Section.Interfaces[0].SemiDiameterMillimeters,9);
        Assert.Equal(4.6,m.Section.Interfaces[3].SemiDiameterMillimeters,9);
        first.PhysicalAperture=new Core.Apertures.CircularAperture(30);
        Assert.Throws<InvalidDataException>(()=>new Housing(lens,new(FitUnmasked:true)));
    }

    [Fact]
    public void FlatLandsPreserveTheSpecifiedCurvedChipZone()
    {
        var lens=Optic.CreateCookeTriplet();
        lens.SurfaceGroup.Items[1].ChipZone=.03;
        var m=new Housing(lens,new(MinimumEdge:.34));
        Assert.True(m.Section.HasLands);
        Assert.True(m.Section.Interfaces[0].Profile!.CapRadius>=9.88-1e-9);
        Assert.True(m.Section.EdgeAfter(4)>=.34);
        lens.SurfaceGroup.Items[1].IsReflective=true;
        Assert.Throws<NotSupportedException>(()=>new Housing(lens,new()));
    }

    [Fact]
    public void AThinCementedElementCannotHideBehindTotalGroupThickness()
    {
        var lens=OpticalAssemblyTests.Prescription();
        lens.SurfaceGroup.Items[1].Thickness=.12;
        lens.SurfaceGroup.Renumber();
        Assert.Contains("边厚",Assert.Throws<NotSupportedException>(()=>new Housing(lens,new())).Message);
        var m=new Housing(lens,new(MinimumEdge:.1));
        Assert.Equal(.12,m.Section.EdgeAfter(0)!.Value,9);
        Assert.Equal(4,m.Section.EdgeAfter(1)!.Value,9);
        Assert.Equal(4.12,Assert.Single(m.Mounts).EdgeThickness,9);
        Assert.Throws<NotSupportedException>(()=>new Housing(lens,new(MinimumEdge:.1,Loading:Loading.Both)));
    }

    [Fact]
    public void InteriorAsphericOverlapIsDetectedEvenWhenCenterAndRimClear()
    {
        var a=new RadialProfile(new EvenAsphereGeometry(0,0,[4,-4]),0,1,1.2);
        var b=new RadialProfile(new PlaneGeometry(),.9,1.2,1.2);
        Assert.True(a.Z(0)<b.Z(0) && a.Z(1.2)<b.Z(1.2));
        Assert.True(a.Z(Math.Sqrt(.5))>b.Z(Math.Sqrt(.5)));
        Assert.False(a.Clears(b));
        Assert.True(a.Clears(new(new PlaneGeometry(),1.01,1.2,1.2)));
    }

    [Theory]
    [InlineData("Double Gauss 28 degree field",true)]
    [InlineData("Even Asphere",true)]
    [InlineData("Cooke 40 degree field",false)]
    [InlineData("Tessar lens using vignetting factors",true)]
    public async Task PrescriptionDeterminesTheSectionAndCalculationsIndependentOfTitle(string example,bool flat)
    {
        var reader=new WorkbenchRuntime(Optic.CreateBlank());
        await reader.LoadAsync(SequentialExampleCatalog.Examples.Single(e=>e.Category=="Objectives" && e.Name==example).FilePath);
        var lens=reader.CurrentOptic;
        var before=lens.SurfaceGroup.Items.Select(s=>(s.SemiDiameter,s.MechanicalSemiDiameter,s.PhysicalAperture)).ToArray();
        var model=new Housing(lens,new());
        lens.Name="Unlabelled";
        var other=new Housing(lens,new());
        Assert.Equal(model.Parts.SelectMany(p=>p.Profile),other.Parts.SelectMany(p=>p.Profile));
        Assert.Equal(before,lens.SurfaceGroup.Items.Select(s=>(s.SemiDiameter,s.MechanicalSemiDiameter,s.PhysicalAperture)).ToArray());
        Assert.Equal(flat,model.Section.HasLands);
        Assert.True(model.BundleComplete);
        Assert.Equal(0,model.BlockedRays);
        Assert.False(model.Refit);
        Assert.True(LabOutput.Stl(model.Parts).Length>84);
        using var report=JsonDocument.Parse(LabOutput.Calculations(model,[]));
        Assert.Equal(model.Mounts.Count,report.RootElement.GetProperty("InsertionOrder").GetArrayLength());
        Assert.Equal(model.Section.Interfaces.Count,report.RootElement.GetProperty("Faces").GetArrayLength());
        if(flat)
        {
            Assert.NotNull(model.ScanIssue);
            Assert.Throws<NotSupportedException>(()=>model.Scene);
            Assert.All(model.Mounts.SelectMany(m=>new[]{m.Front,m.Back}),seat=>
            {
                var p=model.Section.Interfaces[seat.Surface-1].Profile!;
                Assert.Equal(p.Z(seat.Inner),seat.Z,8);
                Assert.Equal(p.Z(seat.Outer),seat.Z,8);
            });
        }
        else Assert.Null(model.ScanIssue);
    }

    [Fact]
    public void ACurvedSurfaceStopIsLocatedBySagAndGapBafflesUseRealRays()
    {
        var lens=Optic.CreateCookeTriplet();
        var ordinary=new Housing(lens,new());
        var stop=Assert.Single(ordinary.Diaphragms);
        Assert.Equal(ApertureMount.Surface,stop.Mount);
        Assert.Equal(4,stop.Surface);
        Assert.Null(stop.PartNumber);
        var f=ordinary.Section.Interfaces[3];
        Assert.Equal(f.Profile!.Z(4.6),stop.Z,10);
        Assert.NotEqual(f.VertexZMillimeters,stop.Z);
        var model=new Housing(lens,new(GapBaffles:true,DiaphragmThickness:.16));
        var rings=model.Diaphragms.Where(d=>d.Role==ApertureRole.GapBaffle).ToArray();
        Assert.Equal(2,rings.Length);
        Assert.Equal(0,model.BlockedRays);
        Assert.True(model.BaffleReferenceRays>0);
        Assert.All(ExternalScan.CheckClearance(model,4096),c=>Assert.Equal(0,c.Loss!.Value,10));
        foreach(var d in rings)
        {
            Assert.Equal(.16,d.Thickness,9);
            Assert.Equal(model.Settings.Margin,d.RadialMargin!.Value,9);
            var p=model.Parts[d.PartNumber!.Value-1];
            Assert.Contains((d.Z,d.Radius!.Value),p.Profile);
            Assert.Contains(p,model.Surfaces.Values);
        }
        Assert.Contains("光阑空间不足",Assert.Throws<NotSupportedException>(()=>
            new Housing(lens,new(GapBaffles:true,DiaphragmThickness:10))).Message);
    }

    [Theory]
    [InlineData("Double Gauss 28 degree field")]
    [InlineData("Relay lens")]
    public async Task PlateThroatIsFixedAndBothSidesAreSeated(string name)
    {
        var reader=new WorkbenchRuntime(Optic.CreateBlank());
        await reader.LoadAsync(SequentialExampleCatalog.Examples.Single(e=>e.Category=="Objectives" && e.Name==name).FilePath);
        var m=new Housing(reader.CurrentOptic,new());
        var d=Assert.Single(m.Diaphragms);
        var face=m.Section.Interfaces[d.Surface!.Value-1];
        Assert.Equal(ApertureMount.Plate,d.Mount);
        Assert.Equal(face.VertexZMillimeters,d.Z,10);
        Assert.Equal(face.SemiDiameterMillimeters,d.Radius!.Value,10);
        var plate=Assert.Single(m.Parts,p=>p.Kind==PartKind.Diaphragm);
        Assert.Equal(d.PartNumber,plate.Number);
        Assert.Equal(m.Settings.DiaphragmThickness,plate.Z1-plate.Z0,10);
        Assert.Equal(d.Radius.Value,plate.MinRadius,10);
        Assert.Contains((d.Z,d.Radius.Value),plate.Profile);
        Assert.True(d.FrontWeb>=m.Settings.MinimumWeb && d.RearWeb>=m.Settings.MinimumWeb);
        var seats=m.Parts.Where(p=>p.Kind==PartKind.Spacer && p.Support==d.Support).OrderBy(p=>p.Z0).ToArray();
        Assert.Equal(2,seats.Length);
        Assert.Equal(seats[0].Z1,plate.Z0,9);
        Assert.Equal(seats[1].Z0,plate.Z1,9);
        Assert.Equal(m.Gaps.Single(g=>g.Span==d.Support).Web,d.FrontWeb.Value+d.RearWeb.Value+d.Thickness,9);
        if(m.ScanIssue==null)
        {
            Assert.Equal(plate.Profile.Count-1,m.Surfaces.Values.Count(p=>p==plate));
            Assert.Contains(m.Scene.Objects,o=>o.Name.StartsWith(plate.Id+" /",StringComparison.Ordinal));
            Assert.NotEmpty(ExternalScan.CheckClearance(m,128));
        }
    }

    [Fact]
    public void UnseatableLensAndInsufficientAirGapFailInsteadOfFloatingAPart()
    {
        var lens=Optic.CreateCookeTriplet();
        Assert.Throws<NotSupportedException>(()=>new Housing(lens,new(MountLand:0)));
        Assert.Throws<NotSupportedException>(()=>new Housing(lens,new(MountLand:.4,Margin:.35)));
        var model=new Housing(OpticalAssemblyTests.Prescription(),new(MountLand:0));
        Assert.Single(model.Mounts);
        Assert.Equal(12,model.Mounts[0].Radius);
        Assert.DoesNotContain(model.Parts,p=>p.Kind==PartKind.Spacer);
        var demo=Optic.CreateDemo();
        foreach(var s in demo.SurfaceGroup.Items) s.CoatingModel=new Core.Coatings.NoneCoatingModel();
        var stopped=new Housing(demo,new());
        var stop=Assert.Single(stopped.Diaphragms);
        Assert.Equal(ApertureMount.Integral,stop.Mount);
        Assert.Equal(PartKind.Retainer,stopped.Parts[stop.PartNumber!.Value-1].Kind);
        Assert.Equal(7,Assert.Single(stopped.Parts,p=>p.Kind==PartKind.Retainer).MinRadius);
        demo.SurfaceGroup.Items[3].Radius=0;
        demo.SurfaceGroup.Items[4].Radius=0;
        demo.SurfaceGroup.Items[3].Thickness=.1;
        demo.SurfaceGroup.Renumber();
        Assert.Contains("隔圈实体厚度",Assert.Throws<NotSupportedException>(()=>new Housing(demo,new())).Message);
    }

    [Fact]
    public void DirectPowerIsComparedToTheSameBeamWithTheCellRemoved()
    {
        var housing=new Housing(Optic.CreateCookeTriplet(),new(Finish:Finish.Black));
        var checks=ExternalScan.CheckClearance(housing,4096);
        Assert.Equal(3,checks.Length);
        foreach(var c in checks)
        {
            Assert.True(c.ReferenceWatts>0);
            Assert.Equal(0,c.Loss!.Value,10);
        }
        var plate=OpticalAssemblyTests.Prescription(glasses:1);
        var longCap=new Housing(plate,new(RingWidth:8,FieldDegrees:40,Finish:Finish.Black));
        var control=ExternalScan.CheckClearance(longCap);
        Assert.Equal(0,control[0].Loss!.Value,9);
        Assert.True(control[^1].Loss>.05);
    }
}

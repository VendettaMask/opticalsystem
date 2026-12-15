namespace OpticalSystemDesign.StrayLight;

public enum ApertureRole { SystemStop, PrescribedMask, GapBaffle }
public enum ApertureMount { Surface, Reference, Plate, Integral }

/// <summary>The edge station is at the clear radius on a curved face, not its vertex.</summary>
public sealed record Diaphragm(int? Surface,ApertureRole Role,ApertureMount Mount,double Z,double? Radius,
    double Thickness,double? BeamRadius,int? PartNumber,string Support,double? OuterRadius=null,
    double? FrontWeb=null,double? RearWeb=null,double? FrontZ=null,double? RearZ=null)
{
    public double? RadialMargin=>Radius-BeamRadius;
    // Overlap of the two faces bearing on the plate at nominal alignment.
    public double? ClampInnerRadius { get; init; }
    public double? ClampOuterRadius { get; init; }
    public double? ClampWidth=>(ClampOuterRadius??OuterRadius)-ClampInnerRadius;
    public int? RetainerNumber { get; init; }
    public Loading? InstalledFrom { get; init; }

    internal static IReadOnlyList<Diaphragm> Collect(LensSection section,IReadOnlyList<Diaphragm> installed,ImagingBundle bundle)
    {
        var rows=installed.ToList();
        foreach(var f in section.Interfaces.Where(f=>f.HasOpening))
        {
            int i=f.SourceSurfaceNumber;
            if(rows.Any(d=>d.Surface==i)) continue;
            double z=f.Profile!=null && f.ApertureRadius is double r && r<=f.Profile.Radius
                ? f.Profile.Z(r):f.VertexZMillimeters;
            rows.Add(new(i,f.IsStop?ApertureRole.SystemStop:ApertureRole.PrescribedMask,
                f.Profile!=null?ApertureMount.Surface:ApertureMount.Reference,z,f.ApertureRadius,0,
                bundle.Count>0?bundle.SurfaceRadii[i]:null,null,$"S{i}"));
        }
        return Array.AsReadOnly(rows.OrderBy(d=>d.Z).ToArray());
    }
}

/// <summary>Locate the clear edge at the prescribed station. A separate plate
/// fits either a barrel register with its own retaining ring or a pair of
/// spacers. Otherwise the channel itself carries the aperture.</summary>
internal sealed class StopBuilder(LensSection section,HousingSettings settings,ImagingBundle bundle,int fixedRank)
{
    private sealed record Rim(int Rank,Diaphragm Info,double From,double To,double FrontSeat,double RearSeat);
    private readonly List<Rim> _rims=[];
    private readonly List<Diaphragm> _installed=[];
    internal IReadOnlyList<Diaphragm> Installed=>_installed.AsReadOnly();
    internal (double Left,double Right)? RequiredPassage { get; private set; }

    internal void Channel(List<(double Z,double R)> path,int rank,int from,int to,double a,double b,double r,double s)
    {
        path.Add((a,r));
        var openings=section.Interfaces.Skip(from).Take(to-from).Where(f=>f.HasOpening).ToArray();
        bool between=from>0 && to<section.Interfaces.Count;
        if(settings.GapBaffles && between && openings.Length==0)
        {
            if(bundle.Count==0 || bundle.MissingBundles!=0 || bundle.Diagnostic!=null)
                throw new NotSupportedException("成像光束不完整，无法确定组间挡光环孔径。");
            double z=(a+b)/2;
            Add(null,ApertureRole.GapBaffle,z,bundle.BaffleRadius(z)+settings.Margin);
        }
        foreach(var f in openings)
            Add(f.SourceSurfaceNumber,f.IsStop?ApertureRole.SystemStop:ApertureRole.PrescribedMask,
                f.VertexZMillimeters,f.SemiDiameterMillimeters);
        path.Add((b,s));

        void Add(int? source,ApertureRole role,double z,double radius)
        {
            double thickness=settings.DiaphragmThickness;
            // An asymmetric bevel can clear a nearby seat. Only the blank
            // shifts, never the aperture edge. Keep relief on both faces.
            double left=path[^1].Z+BarrelDesign.MinimumRelief,right=b-BarrelDesign.MinimumRelief;
            double front=left+thickness<=right?Math.Clamp(z-thickness/2,left,right-thickness):z-thickness/2;
            double back=front+thickness;
            string label=source is int i?$"S{i}":$"S{from} / S{to+1}";
            if(!(radius>0 && front>=left-1e-9 && back<=right+1e-9 && z>front+1e-8 && z<back-1e-8))
                throw new NotSupportedException($"{label} 光阑空间不足。所需 Z={front:G6}–{back:G6} mm，可用 {path[^1].Z:G6}–{b:G6} mm。");
            // The two relieved faces clear the measured bundle. Keep the throat
            // at the prescribed z and radius, even for a non-telecentric beam.
            double Beam(double station)=>role==ApertureRole.GapBaffle?bundle.BaffleRadius(station):bundle.At(station);
            double edgeA=Math.Max(radius+(z-front),Beam(front)+settings.Margin);
            double edgeB=Math.Max(radius+(back-z),Beam(back)+settings.Margin);
            double seatA=Math.Max(edgeA+.1,r),seatB=Math.Max(edgeB+.1,s);
            path.AddRange([(front,seatA),(front,edgeA),(z,radius),(back,edgeB),(back,seatB)]);
            var info=new Diaphragm(source,role,ApertureMount.Integral,z,radius,thickness,
                bundle.Count==0?null:Beam(z),null,label,FrontZ:front,RearZ:back);
            _rims.Add(new(rank,info,front-a,b-back,seatA,seatB));
            r=s;
        }
    }

    internal void Build(PartKind kind,int rank,string support,(double Z,double R)[] points,
        Func<PartKind,int,string,(double Z,double R)[],HousingPart> emit)
    {
        var rims=_rims.Where(x=>x.Rank==rank).ToArray();
        if(kind==PartKind.Barrel && rims.Length==1 && rims[0].Info.Role==ApertureRole.SystemStop
            && rank>0 && rank<2*section.Groups.Count && Recess(rims[0])) return;
        if(kind==PartKind.Spacer && rims.Length==1 && Split(rims[0])) return;
        var owner=emit(kind,rank,support,points);
        foreach(var rim in rims)
            _installed.Add(rim.Info with {PartNumber=owner.Number,Support=support});

        bool Recess(Rim rim)
        {
            if(bundle.Count==0 || bundle.MissingBundles!=0 || bundle.Diagnostic!=null) return false;
            var d=rim.Info;
            double front=d.FrontZ!.Value,back=d.RearZ!.Value;
            int first=Array.IndexOf(points,(front,rim.FrontSeat));
            int last=Array.IndexOf(points,(back,rim.RearSeat));
            if(first<2 || last<=first || last+2>=points.Length) return false;
            int k=rank/2;
            var a=section.Interfaces[section.Groups[k-1].Last].Profile!;
            var b=section.Interfaces[section.Groups[k].First].Profile!;
            double start=Math.Max(points[first-1].Z,a.Bounds(0,a.Radius).High)+BarrelDesign.MinimumRelief;
            double end=Math.Min(points[last+1].Z,b.Bounds(0,b.Radius).Low)-BarrelDesign.MinimumRelief;
            double bevel=Math.Max(points[first+1].R,points[last-1].R);
            // Assemble the plate and its own retainer in the empty barrel.
            // The glass loads on the original two independent barrel shoulders.
            foreach(int sign in front-start>=end-back?new[]{1,-1}:new[]{-1,1})
            {
                double entry=sign==1?front:back,seat=sign==1?back:front;
                double mouth=entry-sign*settings.RingWidth;
                double shoulder=seat+sign*Math.Max(settings.MinimumWeb,settings.Wall);
                if(Math.Min(mouth,shoulder)<start || Math.Max(mouth,shoulder)>end) continue;
                double fit=settings.Clearance;
                double bore=Math.Max(bevel+Math.Max(.1,2*fit),
                    Math.Max(bundle.At(mouth),bundle.At(shoulder))+settings.Margin);
                // Match the nominal thread-cylinder convention of the end
                // retainers. The nose clears the register axially and radially.
                double contact=bore+settings.Wall;
                double outer=contact+fit;
                double register=outer+fit;
                double thread=register+settings.Wall*.35;
                double access=sign==1?points[first-1].R:points[last+1].R;
                double lipRadius=sign==1?points[first-2].R:points[last+2].R;
                if(thread+fit>Math.Min(access,lipRadius) || bore+fit>Math.Min(points[first-1].R,points[last+1].R))
                {
                    // A wider glass bearing may have closed the insertion path.
                    // Try the opposite side first, then reserve the actual ring
                    // passage without reducing the original support at the rim.
                    double left=sign==1?thread+fit:bore+fit;
                    double right=sign==1?bore+fit:thread+fit;
                    if(left<=section.Groups[k-1].Clear+settings.Margin &&
                        right<=section.Groups[k].Clear+settings.Margin)
                        RequiredPassage??=(left,right);
                    continue;
                }
                RequiredPassage=null;
                double runout=Math.Min(.1,settings.RingWidth*.25);
                double neck=entry-sign*runout,lip=entry-sign*2*runout;
                // Work from the insertion side inwards, reversing the two
                // meridians for an image-side installation.
                double far=sign==1?points[last+1].R:points[first-1].R;
                (double Z,double R)[] pocket=[(mouth,access),(mouth,thread),(neck,thread),(neck,register),
                    (seat,register),(seat,bore),(shoulder,bore),(shoulder,far)];
                (double Z,double R)[] ring=[(mouth,bore),(entry,bore),(entry,contact),(lip,contact),
                    (lip,thread),(mouth,thread)];
                if(sign<0) {Array.Reverse(pocket);Array.Reverse(ring);}
                var plate=points[(first+1)..last].Append((back,outer)).Append((front,outer)).ToArray();
                emit(kind,rank,support,[..points[..first],..pocket,..points[(last+1)..]]);
                var part=emit(PartKind.Diaphragm,rank,d.Support,plate);
                var retainer=emit(PartKind.StopRetainer,rank,d.Support,ring);
                _installed.Add(d with {Mount=ApertureMount.Plate,PartNumber=part.Number,Support=support,
                    OuterRadius=outer,ClampInnerRadius=bore,ClampOuterRadius=contact,RetainerNumber=retainer.Number,
                    InstalledFrom=sign==1?Loading.Front:Loading.Rear});
                return true;
            }
            return false;
        }

        bool Split(Rim rim)
        {
            if(Math.Min(rim.From,rim.To)<settings.MinimumWeb-1e-9) return false;
            var info=rim.Info;
            double front=info.FrontZ!.Value,back=info.RearZ!.Value;
            int first=Array.IndexOf(points,(front,rim.FrontSeat));
            int last=Array.IndexOf(points,(back,rim.RearSeat));
            if(first<0 || last<=first) return false;
            for(int i=last+1;i<points.Length-1;i++)
            {
                var p=points[i];var q=points[i+1];
                // No outside step through the plate or its radial support.
                if(p.Z<=back || q.Z>=front || p.R!=q.R ||
                    p.R-Math.Max(rim.FrontSeat,rim.RearSeat)<.1-1e-9) continue;
                var left=points[..first].ToList();
                var right=new List<(double Z,double R)>();
                double bevel=Math.Max(points[first+1].R,points[last-1].R);
                double clamp=AddSeats(rim,bevel,left,right);
                left.Add((front,p.R));
                left.AddRange(points[(i+1)..]);
                right.AddRange(points[(last+1)..(i+1)]);
                right.Add((back,p.R));
                var plate=points[(first+1)..last].Append((back,p.R)).Append((front,p.R)).ToArray();
                string id=info.Surface is int n?$"S{n}":support;
                var plateKind=info.Role==ApertureRole.GapBaffle?PartKind.GapBaffle:PartKind.Diaphragm;
                // Emit in actual loading order, with both seats abutting the plate.
                bool frontLoaded=rank<fixedRank;
                emit(PartKind.Spacer,rank,support,(frontLoaded?right:left).ToArray());
                var part=emit(plateKind,rank,id,plate);
                emit(PartKind.Spacer,rank,support,(frontLoaded?left:right).ToArray());
                _installed.Add(info with {Mount=ApertureMount.Plate,PartNumber=part.Number,Support=support,
                    OuterRadius=p.R,FrontWeb=rim.From,RearWeb=rim.To,ClampInnerRadius=clamp});
                return true;
            }
            return false;
        }
    }

    // Bring the spacer bores in towards a common clamping annulus instead of
    // pinching the plate between two unrelated lens diameters. Leave a short
    // cylindrical land behind each face, then flare out towards the glass.
    private double AddSeats(Rim rim,double bevel,List<(double Z,double R)> left,List<(double Z,double R)> right)
    {
        var d=rim.Info;
        double front=d.FrontZ!.Value,back=d.RearZ!.Value;
        double original=Math.Max(rim.FrontSeat,rim.RearSeat);
        if(d.Role!=ApertureRole.GapBaffle && bundle.Count>0 && bundle.MissingBundles==0 && bundle.Diagnostic==null)
        {
            int k=rim.Rank/2;
            var a=section.Interfaces[section.Groups[k-1].Last].Profile!;
            var b=section.Interfaces[section.Groups[k].First].Profile!;
            // Start the tapers beyond the entire glass envelopes, even for
            // convex or aspheric surfaces protruding into the air gap.
            double start=Math.Max(front-rim.From,a.Bounds(0,a.Radius).High+BarrelDesign.MinimumRelief);
            double end=Math.Min(back+rim.To,b.Bounds(0,b.Radius).Low-BarrelDesign.MinimumRelief);
            double u=front-settings.MinimumWeb,v=back+settings.MinimumWeb;
            if(u>start+1e-8 && v<end-1e-8)
            {
                // A nominal 1:1 maximum taper, with clearance for the bevel,
                // the two independent radial fits and the measured beam.
                double bore=Math.Max(rim.FrontSeat-(u-start),rim.RearSeat-(end-v));
                double relief=Math.Max(.1,2*settings.Clearance);
                bore=Math.Max(bore,bevel+relief);
                bore=Math.Max(bore,Math.Max(bundle.At(u),bundle.At(v))+settings.Margin);
                if(bore<Math.Min(rim.FrontSeat,rim.RearSeat)-1e-8)
                {
                    if(start>left[^1].Z+1e-8) left.Add((start,rim.FrontSeat));
                    left.AddRange([(u,bore),(front,bore)]);
                    right.AddRange([(back,bore),(v,bore)]);
                    if(end<back+rim.To-1e-8) right.Add((end,rim.RearSeat));
                    return bore;
                }
            }
        }
        left.Add((front,rim.FrontSeat));
        right.Add((back,rim.RearSeat));
        return original;
    }
}

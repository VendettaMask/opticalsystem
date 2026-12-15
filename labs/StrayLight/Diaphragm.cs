namespace OpticalSystemDesign.StrayLight;

public enum ApertureRole { SystemStop, PrescribedMask, GapBaffle }
public enum ApertureMount { Surface, Reference, Plate, Integral }

/// <summary>The edge station is at the clear radius on a curved face, not its vertex.</summary>
public sealed record Diaphragm(int? Surface,ApertureRole Role,ApertureMount Mount,double Z,double? Radius,
    double Thickness,double? BeamRadius,int? PartNumber,string Support,double? OuterRadius=null,
    double? FrontWeb=null,double? RearWeb=null,double? FrontZ=null,double? RearZ=null)
{
    public double? RadialMargin=>Radius-BeamRadius;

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

/// <summary>Form a finite annular diaphragm in a channel. A removable plate
/// requires two axial seats, a continuous outside bore and two usable spacers.
/// The same rim stays integral in a shoulder, retainer or short spacer.</summary>
internal sealed class StopBuilder(LensSection section,HousingSettings settings,ImagingBundle bundle,int fixedRank)
{
    private sealed record Rim(int Rank,Diaphragm Info,double From,double To,double FrontSeat,double RearSeat);
    private readonly List<Rim> _rims=[];
    private readonly List<Diaphragm> _installed=[];
    internal IReadOnlyList<Diaphragm> Installed=>_installed.AsReadOnly();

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
        if(kind==PartKind.Spacer && rims.Length==1 && Split(rims[0])) return;
        var owner=emit(kind,rank,support,points);
        foreach(var rim in rims)
            _installed.Add(rim.Info with {PartNumber=owner.Number,Support=support});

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
                var left=points[..(first+1)].Append((front,p.R)).Concat(points[(i+1)..]).ToArray();
                var right=points[last..(i+1)].Append((back,p.R)).ToArray();
                var plate=points[(first+1)..last].Append((back,p.R)).Append((front,p.R)).ToArray();
                string id=info.Surface is int n?$"S{n}":support;
                var plateKind=info.Role==ApertureRole.GapBaffle?PartKind.GapBaffle:PartKind.Diaphragm;
                // Emit in actual loading order, with both seats abutting the plate.
                bool frontLoaded=rank<fixedRank;
                emit(PartKind.Spacer,rank,support,frontLoaded?right:left);
                var part=emit(plateKind,rank,id,plate);
                emit(PartKind.Spacer,rank,support,frontLoaded?left:right);
                _installed.Add(info with {Mount=ApertureMount.Plate,PartNumber=part.Number,Support=support,
                    OuterRadius=p.R,FrontWeb=rim.From,RearWeb=rim.To});
                return true;
            }
            return false;
        }
    }
}

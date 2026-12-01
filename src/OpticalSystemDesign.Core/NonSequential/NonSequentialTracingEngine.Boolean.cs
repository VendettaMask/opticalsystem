using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Rays;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    private sealed record BooleanBoundary(double Distance, int Parent, SceneHit Hit);

    private static LocalHit? IntersectBoolean(NonSequentialDocument document, Vector3D origin, Vector3D direction, BooleanSolidParameters solid)
    {
        // The result's local frame is the frame of the first expression letter. Parent poses remain live.
        var worldOrigin=document.ToWorldPoint(solid.FrameId,origin);
        var worldDirection=Normalize(document.ToWorldDirection(solid.FrameId,direction));
        var events=new List<BooleanBoundary>();
        var inside=new bool[solid.ParentIds.Count];
        for(var parent=0;parent<solid.ParentIds.Count;parent++)
        {
            var item=document.FindObject(solid.ParentIds[parent]);
            var probe=new RealRay(worldOrigin,worldDirection,550);var first=true;
            // Bounded work, with the same surface separation contract as ordinary NSC tracing.
            for(var crossing=0;;crossing++)
            {
                ComputationCancellation.ThrowIfCancellationRequested();
                if(crossing>=256)throw new InvalidOperationException("组合实体单条光线超过 256 个父对象边界。");
                var hit=Intersect(document,item,probe);if(hit is null)break;
                var distance=Dot(hit.WorldPoint-worldOrigin,worldDirection);
                if(events.Count>0&&distance<=0)throw new InvalidOperationException("组合实体边界未向前推进。");
                if(Math.Abs(Dot(hit.WorldNormal,worldDirection))>1e-10)
                {
                    if(first){inside[parent]=!hit.Entering;first=false;}
                    events.Add(new(distance,parent,hit));
                }
                probe=probe with {Origin=hit.WorldPoint+worldDirection*OriginOffset};
            }
        }
        events.Sort((a,b)=>a.Distance.CompareTo(b.Distance));
        for(var i=0;i<events.Count;)
        {
            var before=solid.Evaluate(inside);var start=i;var distance=events[i].Distance;
            do {inside[events[i].Parent]=events[i].Hit.Entering;i++;}
            while(i<events.Count&&Math.Abs(events[i].Distance-distance)<=1e-9);
            var after=solid.Evaluate(inside);
            if(before==after)continue;
            var boundary=events[start];var hit=boundary.Hit;
            var normal=Normalize(document.ToLocalDirection(solid.FrameId,hit.WorldNormal));
            if((Dot(direction,normal)<0)!=after)normal=-1*normal;
            return new(origin+direction*distance,normal,checked(boundary.Parent*1_000_000+hit.FaceNumber),after,true);
        }
        return null;
    }

    internal static bool BooleanContains(NonSequentialDocument document,BooleanSolidParameters solid,Vector3D point)
    {
        var world=document.ToWorldPoint(solid.FrameId,point);
        // A non-axis-aligned probe avoids the common axial edge degeneracies of planar primitives.
        var direction=Normalize(new Vector3D(.3183098861837907,.4142135623730951,1));
        Span<bool> inside=stackalloc bool[10];
        for(var i=0;i<solid.ParentIds.Count;i++)
        {
            var hit=Intersect(document,document.FindObject(solid.ParentIds[i]),new(world,direction,550));
            inside[i]=hit is {Entering:false,IsSolid:true};
        }
        return solid.Evaluate(inside);
    }

    internal static int BooleanFaceContribution(NonSequentialDocument document,BooleanSolidParameters solid,int parent,Vector3D point)
    {
        var world=document.ToWorldPoint(solid.FrameId,point);
        var direction=Normalize(new Vector3D(.3183098861837907,.4142135623730951,1));
        Span<bool> inside=stackalloc bool[10];
        for(var i=0;i<solid.ParentIds.Count;i++)
        {
            if(i==parent)continue;
            var hit=Intersect(document,document.FindObject(solid.ParentIds[i]),new(world,direction,550));
            inside[i]=hit is {Entering:false,IsSolid:true};
        }
        inside[parent]=false;var outside=solid.Evaluate(inside);
        inside[parent]=true;var interior=solid.Evaluate(inside);
        return outside==interior?0:interior?1:-1;
    }
}

using System.Runtime.CompilerServices;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    private sealed class CompiledLensArray
    {
        internal readonly Aabb[] Instances;
        internal readonly Aabb Bounds;
        internal CompiledLensArray(LensArrayParameters array,StandardLensParameters element)
            : this(array.Bounds(element)) { }
        internal CompiledLensArray((Vector3D Min,Vector3D Max)[] boxes)
        {
            Instances=boxes.Select(b=>new Aabb(b.Min,b.Max)).ToArray();
            Bounds=new(new(Instances.Min(b=>b.Minimum.X),Instances.Min(b=>b.Minimum.Y),Instances.Min(b=>b.Minimum.Z)),
                new(Instances.Max(b=>b.Maximum.X),Instances.Max(b=>b.Maximum.Y),Instances.Max(b=>b.Maximum.Z)));
        }
    }
    private static readonly ConditionalWeakTable<LensArrayParameters,ConditionalWeakTable<StandardLensParameters,CompiledLensArray>> Arrays=new();
    private static CompiledLensArray ArrayGeometry(LensArrayParameters array,StandardLensParameters element)=>
        Arrays.GetValue(array,static _=>new()).GetValue(element,lens=>new(array,lens));
    private static readonly ConditionalWeakTable<object,ConditionalWeakTable<LensArrayParameters,CompiledLensArray>> BooleanArrays=new();
    private static CompiledLensArray ArrayGeometry(NonSequentialDocument document,LensArrayParameters array)
    {
        var template=array.Template(document);
        if(template.Parameters is StandardLensParameters lens)return ArrayGeometry(array,lens);
        var solid=(BooleanSolidParameters)template.Parameters;
        return BooleanArrays.GetValue(document.GeometryLookupIdentity,static _=>new())
            .GetValue(array,a=>new(BooleanArrayInstanceBounds(document,a,solid)));
    }

    private static LocalHit? IntersectArray(NonSequentialDocument document,Vector3D origin,Vector3D direction,LensArrayParameters array)
    {
        var element=array.Template(document).Parameters;var geometry=ArrayGeometry(document,array);
        var ray=new RealRay(origin,direction,550);LocalHit? nearest=null;var best=double.PositiveInfinity;
        for(var i=0;i<array.Placements.Count;i++)
        {
            Services.ComputationCancellation.ThrowIfCancellationRequested();
            if(!geometry.Instances[i].Hits(ray))continue;
            var frame=array.Placements[i];var pointIn=frame.ToLocalPoint(origin);var directionIn=frame.ToLocalDirection(direction);
            var hit=element is StandardLensParameters lens ? IntersectLens(pointIn,directionIn,lens)
                : IntersectBoolean(document,pointIn,directionIn,(BooleanSolidParameters)element);
            if(hit is null)continue;
            var point=frame.ToGlobalPoint(hit.Point);var distance=(point-origin).Length;
            if(distance>=best)continue;
            nearest=hit with {Point=point,Normal=frame.ToGlobalDirection(hit.Normal)};best=distance;
        }
        return nearest;
    }

    internal static int OpticalOrder(NonSequentialDocument document,NonSequentialObjectDefinition item)=>
        document.IndexOf(item.Parameters is LensArrayParameters array?array.TemplateId:item.Id);

    internal static (Vector3D Min,Vector3D Max)[] BooleanArrayInstanceBounds(NonSequentialDocument document,LensArrayParameters array,
        BooleanSolidParameters solid)
    {
        var boxes=solid.ParentIds.Select(id=>
        {
            var parent=document.FindObject(id);
            Vector3D min,max;
            if(parent.Parameters is MeshObjectParameters mesh)
            {var asset=document.FindMeshAsset(mesh.MeshAssetId);min=asset.BoundsMinimum;max=asset.BoundsMaximum;}
            else if(parent.Parameters is StandardLensParameters lens)
            {var b=StandardLensBoundary.Bounds(lens);min=new(-b.X,-b.Y,b.MinZ);max=new(b.X,b.Y,b.MaxZ);}
            else
            {
                var world=BoundedObject.Create(document,parent).Bounds;
                return Transform(world.Minimum,world.Maximum,p=>document.ToLocalPoint(solid.FrameId,p));
            }
            return Transform(min,max,p=>document.ToLocalPoint(solid.FrameId,document.ToWorldPoint(parent.Id,p)));
        }).ToArray();
        var bound=boxes[solid.Expression[0]-'A'];
        for(var i=1;i<solid.Expression.Length;i+=2)
        {
            var right=boxes[solid.Expression[i+1]-'A'];
            bound=solid.Expression[i] switch
            {
                '&'=>new(new(Math.Max(bound.Minimum.X,right.Minimum.X),Math.Max(bound.Minimum.Y,right.Minimum.Y),Math.Max(bound.Minimum.Z,right.Minimum.Z)),
                    new(Math.Min(bound.Maximum.X,right.Maximum.X),Math.Min(bound.Maximum.Y,right.Maximum.Y),Math.Min(bound.Maximum.Z,right.Maximum.Z))),
                '-'=>bound,'$'=>right,
                _=>new(new(Math.Min(bound.Minimum.X,right.Minimum.X),Math.Min(bound.Minimum.Y,right.Minimum.Y),Math.Min(bound.Minimum.Z,right.Minimum.Z)),
                    new(Math.Max(bound.Maximum.X,right.Maximum.X),Math.Max(bound.Maximum.Y,right.Maximum.Y),Math.Max(bound.Maximum.Z,right.Maximum.Z)))
            };
        }
        if(bound.Minimum.X>=bound.Maximum.X||bound.Minimum.Y>=bound.Maximum.Y||bound.Minimum.Z>=bound.Maximum.Z)
            throw new NotSupportedException("布尔阵列模板没有有限的正体积包围范围。");
        return array.Bounds(bound.Minimum,bound.Maximum);

        static Aabb Transform(Vector3D minimum,Vector3D maximum,Func<Vector3D,Vector3D> map)
        {
            var p=(from x in new[]{minimum.X,maximum.X} from y in new[]{minimum.Y,maximum.Y} from z in new[]{minimum.Z,maximum.Z}
                select map(new(x,y,z))).ToArray();
            return new(new(p.Min(v=>v.X),p.Min(v=>v.Y),p.Min(v=>v.Z)),new(p.Max(v=>v.X),p.Max(v=>v.Y),p.Max(v=>v.Z)));
        }
    }
}

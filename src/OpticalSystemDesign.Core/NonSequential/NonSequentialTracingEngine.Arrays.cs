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
        {
            Instances=array.Bounds(element).Select(b=>new Aabb(b.Min,b.Max)).ToArray();
            Bounds=new(new(Instances.Min(b=>b.Minimum.X),Instances.Min(b=>b.Minimum.Y),Instances.Min(b=>b.Minimum.Z)),
                new(Instances.Max(b=>b.Maximum.X),Instances.Max(b=>b.Maximum.Y),Instances.Max(b=>b.Maximum.Z)));
        }
    }
    private static readonly ConditionalWeakTable<LensArrayParameters,ConditionalWeakTable<StandardLensParameters,CompiledLensArray>> Arrays=new();
    private static CompiledLensArray ArrayGeometry(LensArrayParameters array,StandardLensParameters element)=>
        Arrays.GetValue(array,static _=>new()).GetValue(element,lens=>new(array,lens));

    private static LocalHit? IntersectArray(NonSequentialDocument document,Vector3D origin,Vector3D direction,LensArrayParameters array)
    {
        var element=array.Element(document);var geometry=ArrayGeometry(array,element);
        var ray=new RealRay(origin,direction,550);LocalHit? nearest=null;var best=double.PositiveInfinity;
        for(var i=0;i<array.Placements.Count;i++)
        {
            Services.ComputationCancellation.ThrowIfCancellationRequested();
            if(!geometry.Instances[i].Hits(ray))continue;
            var frame=array.Placements[i];var hit=IntersectLens(frame.ToLocalPoint(origin),frame.ToLocalDirection(direction),element);
            if(hit is null)continue;
            var point=frame.ToGlobalPoint(hit.Point);var distance=(point-origin).Length;
            if(distance>=best)continue;
            nearest=hit with {Point=point,Normal=frame.ToGlobalDirection(hit.Normal)};best=distance;
        }
        return nearest;
    }

    internal static int OpticalOrder(NonSequentialDocument document,NonSequentialObjectDefinition item)=>
        document.IndexOf(item.Parameters is LensArrayParameters array?array.TemplateId:item.Id);
}

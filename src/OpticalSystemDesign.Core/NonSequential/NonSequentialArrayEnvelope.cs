using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Scattering;

namespace OpticalSystemDesign.Core.NonSequential;

// A sufficient separation certificate, never an approximate replacement for CSG.
// The Boolean result lies within a chosen parent. Projecting every vertex gives
// an enclosing interval even for a concave mesh; separation of those intervals
// proves separation of the exact results without changing their geometry.
internal sealed class NonSequentialArrayEnvelope(Vector3D[] vertices,Vector3D[] normals)
{
    internal static NonSequentialArrayEnvelope? Create(NonSequentialDocument document,BooleanSolidParameters solid)
    {
        var candidates=new HashSet<int>{solid.Expression[0]-'A'};
        for(var i=1;i<solid.Expression.Length;i+=2)
        {
            var right=solid.Expression[i+1]-'A';
            switch(solid.Expression[i])
            {
                case '&':candidates.Add(right);break;
                case '-':break;
                case '$':candidates.Clear();candidates.Add(right);break;
                default:candidates.IntersectWith([right]);break;
            }
        }
        foreach(var slot in candidates)
        {
            var parent=document.FindObject(solid.ParentIds[slot]);
            if(parent.Parameters is not MeshObjectParameters mesh)continue;
            var asset=document.FindMeshAsset(mesh.MeshAssetId);
            if(!asset.HasGeometry||!asset.IsClosed||!asset.IsManifold||!asset.IsOrientable||!asset.IsConnected
                ||asset.HasSelfIntersections||asset.SignedVolumeCubicMillimeters<=0)continue;
            var g=asset.GetGeometry();if(g.Vertices.Count>4096||g.Triangles.Count>8192)continue;
            var normals=new List<Vector3D>();
            foreach(var triangle in g.Triangles)
            {
                Services.ComputationCancellation.ThrowIfCancellationRequested();
                var a=g.Vertices[triangle.A];var n=BsdfContext.Cross(g.Vertices[triangle.B]-a,g.Vertices[triangle.C]-a);
                if(n.Length==0)continue;n/=n.Length;
                if(normals.All(other=>Math.Abs(BsdfContext.Dot(n,other))<1-1e-12))normals.Add(n);
                if(normals.Count>=512)break;
            }
            if(normals.Count==0)continue;
            var vertices=g.Vertices.Select(p=>document.ToLocalPoint(solid.FrameId,document.ToWorldPoint(parent.Id,p))).ToArray();
            return new(vertices,normals.Select(n=>document.ToLocalDirection(solid.FrameId,document.ToWorldDirection(parent.Id,n))).ToArray());
        }
        return null;
    }

    internal bool Separates(CoordinateSystem a,CoordinateSystem b)
    {
        // All instances use the same fixed element tilt, so relative placements
        // are translations. Project the common envelope once per tested normal.
        var shift=b.Origin-a.Origin;
        foreach(var normal in normals)
        {
            var low=double.PositiveInfinity;var high=double.NegativeInfinity;
            foreach(var p in vertices){var d=BsdfContext.Dot(p,normal);low=Math.Min(low,d);high=Math.Max(high,d);}
            var separation=Math.Abs(BsdfContext.Dot(shift,a.ToGlobalDirection(normal)));
            var margin=1e-7+1e-12*(Math.Abs(low)+Math.Abs(high)+separation);
            if(separation>high-low+margin)return true;
        }
        return false;
    }
}

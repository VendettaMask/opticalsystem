using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Rays;

namespace OpticalSystemDesign.Core.NonSequential;

public sealed partial class NonSequentialDocumentTracer
{
    private sealed record CrystalVolume(Guid Id, CrystalMedium Medium, bool Extraordinary, double PhaseIndex);
    private sealed record CrystalChild(RealRay Ray, NonSequentialFieldState Field, string Material,
        HashSet<Guid> Inside, CrystalVolume? Crystal, bool Reflected, bool Suppressed);

    private static IEnumerable<CrystalChild> CrystalBoundary(NonSequentialDocument document, BvhNode? bvh,
        BranchState state, SceneHit hit, MaterialRegistry materials, IMaterial incidentMaterial, HashSet<Guid>? trackedInside)
    {
        var wavelength = state.Ray.WavelengthNanometers;
        var next = hit.Entering ? hit.Item : SolidBeyond(document, bvh, state.Ray, hit, trackedInside);
        var name = next is null ? OutsideMaterial(document, hit.Item) : SolidMaterial(next, document);
        var destination = materials.Resolve(name);
        var from = state.Crystal?.Medium ?? CrystalMedium.Isotropic(incidentMaterial.RefractiveIndex(wavelength));
        var to = CrystalMedium.Isotropic(destination.RefractiveIndex(wavelength));
        var entering = next?.Parameters.Waveplate;
        var leaving = state.Crystal is null ? null : document.FindObject(state.Crystal.Id).Parameters.Waveplate;
        if (!hit.Entering && hit.Item.Parameters.Waveplate is { SplitEigenmodes: true } && state.Crystal is null)
            throw new NotSupportedException("晶体内部起始光线需要指定本征模式。");
        if (entering is { SplitEigenmodes: true })
        {
            var axis = Normalize(document.ToWorldDirection(next!.Id, entering.LocalAxis));
            var extra = materials.Resolve(entering.ExtraordinaryMaterial);
            to = new(to.OrdinaryIndex, extra.RefractiveIndex(wavelength), axis);
        }
        var transmission = hit.Item.Parameters.IdealCoatings?.Transmission(hit.FaceNumber, true);
        var suppress = leaving?.TraceReflections == false || entering?.TraceReflections == false;
        var children = NonSequentialCrystal.Split(from, state.Crystal?.Extraordinary == true, to,
            state.Ray.Direction, hit.WorldNormal, state.Field!, transmission);
        foreach (var mode in children)
        {
            var direction = mode.Direction;
            var ray = state.Ray with
            {
                Origin = hit.WorldPoint + direction * OriginOffset,
                Direction = direction,
                Intensity = state.Ray.Intensity * mode.Fraction
            };
            var inside = new HashSet<Guid>(state.InsideObjects);
            CrystalVolume? crystal = null;
            if (mode.Reflected)
            {
                if (state.Crystal is { } previous)
                    crystal = new(previous.Id, from, mode.Extraordinary, mode.PhaseIndex);
            }
            else
            {
                if (state.Crystal is { } previous) inside.Remove(previous.Id);
                if (!hit.Entering) inside.Remove(hit.Item.Id);
                if (next is not null) inside.Add(next.Id);
                if (entering is { SplitEigenmodes: true })
                    crystal = new(next!.Id, to, mode.Extraordinary, mode.PhaseIndex);
            }
            yield return new(ray, mode.Field, mode.Reflected ? state.MaterialName : name,
                inside, crystal, mode.Reflected, mode.Reflected && suppress);
        }
    }
}

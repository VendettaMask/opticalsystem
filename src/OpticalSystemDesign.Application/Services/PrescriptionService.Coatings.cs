using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class PrescriptionService
{
    public ProjectCoatings CaptureCoatings(OpticalWorkbenchMode mode)
    {
        lock (Gate)
        {
            var waves = mode == OpticalWorkbenchMode.NonSequential
                ? Runtime.CurrentNonSequentialDocument.Wavelengths.Select(w => (w.Nanometers, w.IsPrimary)).ToArray()
                : Runtime.Wavelengths.Select(w => (w.Nanometers, w.IsPrimary)).ToArray();
            var wavelengths = waves.Select(w => w.Nanometers).Distinct().Order().ToArray();
            var primary = waves.FirstOrDefault(w => w.IsPrimary).Nanometers;
            if (mode == OpticalWorkbenchMode.NonSequential) return new(SceneCoatings().ToArray(), wavelengths, primary);
            var result = new List<ProjectCoating>();
            var surfaces = Runtime.CurrentOptic.SurfaceGroup.Items;
            for (int i = 1; i < surfaces.Count - 1; i++)
            {
                var original = surfaces[i];
                if (original.InteractionModel is CoordinateReferenceInteractionModel ||
                    original.CoatingModel is NoneCoatingModel && original.ReferencedCoating is null && !original.IsReflective)
                    continue;
                var surface = original.Clone();
                var mirror = surface.IsReflective && surface.CoatingModel is NoneCoatingModel;
                var name = surface.ReferencedCoating ?? (mirror ? "Al" : surface.Coating);
                var description = mirror ? "Al (n = 0.7, k = 7) · T = 0" :
                    surface.CoatingModel is SimpleCoatingModel ? "固定功率" :
                    $"{surface.MaterialBefore.Name} → {surface.MaterialAfter.Name}";
                result.Add(new($"surface:{i}", name, $"S{i}  {surface.Label}".Trim(), description,
                    () => SurfaceCoatingAnalysis.FromSurface(surface),
                    (surface.CoatingModel as CoherentMultilayerCoating)?.Layers, surface.ReferencedCoating,
                    ConstantPower: surface.CoatingModel is SimpleCoatingModel));
            }
            return new(result, wavelengths, primary);
        }
    }

    private IEnumerable<ProjectCoating> SceneCoatings()
    {
        var scene = Runtime.CurrentNonSequentialDocument;
        int number = 0;
        foreach (var item in scene.Objects)
        {
            number++;
            string Location(int face) => $"#{number}  {item.Name} · F{face}";
            if (item.Parameters is Core.NonSequential.BoxParameters { SpectralCoating: { } table })
            {
                var response = new SurfaceCoatingResponse(table.Name, (nm, _, _) => Lossless(table.Transmission(nm)));
                yield return new($"{item.Id}:table", table.Name, Location(table.FaceNumber), "离散分光膜",
                    () => response, DiscreteNm: table.Samples.Select(sample => sample.Nanometers).ToArray());
            }
            foreach (var face in item.Parameters.IdealCoatings?.Faces ?? [])
            {
                var response = new SurfaceCoatingResponse("Ideal", (_, _, _) => Lossless(face.Transmittance));
                yield return new($"{item.Id}:ideal:{face.FaceNumber}", $"Ideal · T = {face.Transmittance:P3}",
                    Location(face.FaceNumber), "理想无损膜", () => response, ConstantPower: true);
            }
            if (item.Parameters is Core.NonSequential.StandardLensParameters { LayeredCoating: { } film })
            {
                ProjectCoating entry;
                try
                {
                    var stack = NonSequentialDocumentTracer.CaptureLayeredCoating(scene, item, Runtime.CurrentOptic.Materials);
                    entry = new($"{item.Id}:film", film.Name, Location(film.FaceNumber),
                        $"{stack.Incident} → {stack.Substrate} · λ₀ = {film.ReferenceNanometers:G8} nm",
                        () => stack.Response, stack.Layers);
                }
                catch (Exception error) when (error is ArgumentException or InvalidDataException or KeyNotFoundException or NotSupportedException)
                {
                    entry = new($"{item.Id}:film", film.Name, Location(film.FaceNumber), error.Message);
                }
                yield return entry;
            }
        }

        static ThinFilmPower Lossless(double t) => new(1 - t, t, 0, Math.Log(t));
    }
}

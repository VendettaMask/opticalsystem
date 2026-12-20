using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Raytrace;

namespace OpticalSystemDesign.Core.Analysis;

internal sealed partial class MetalAnalysisDevice
{
    // One synchronous MTF evaluation. Physical pupil coordinates depend on
    // the grid only. Unaimed launches additionally depend on the field. No
    // indices of refraction, hit states or optical paths are shared between bands.
    private static readonly AsyncLocal<MtfGrid?> CurrentGrid = new();

    // The validation harness can interleave the previous and current
    // schedules in the same process. Never override device eligibility.
    internal static readonly AsyncLocal<bool> PreviousSchedule = new();
    internal static readonly AsyncLocal<bool> PhaseSeven = new();
    internal static bool UseCurrentSchedule => !PhaseSeven.Value && !PreviousSchedule.Value;

    private sealed class MtfGrid(Optic optic, MtfGrid? previous) : IDisposable
    {
        internal readonly Optic Optic = optic;
        internal readonly AnalysisGpuSession? Session = AnalysisGpuSession.Current;
        internal readonly int Owner = Environment.CurrentManagedThreadId;
        internal PupilHit[]? Scratch;
        internal PupilGridSpecification? Grid;
        internal List<PupilSample>? Nodes;
        internal (double Hx, double Hy) Field;
        internal Launch[]? Launches;
        internal int[] Indices = [];
        internal double[] Powers = [];

        internal IReadOnlyList<Wavelength>? Bands;
        internal int Band;
        internal TraceBuffers? Pending;

        internal void Discard()
        {
            Pending?.Dispose();
            Pending = null;
            // A changed primary wavelength can move the entrance pupil.
            // An invalid batch must not seed its replacement with old rays.
            Launches = null;
            Indices = [];
            Powers = [];
        }

        public void Dispose()
        {
            CurrentGrid.Value = previous;
            Discard();
        }
    }

    internal static IDisposable? BeginMtfGrid(Optic optic, int width, int bands)
    {
        if (bands < 2 || width is < 32 or > 512 || AnalysisGpuSession.Current is null
            || !AnalysisGpuSession.IsAppleSilicon) return null;
        return CurrentGrid.Value = new MtfGrid(optic, CurrentGrid.Value);
    }

    internal static List<PupilSample>? MtfNodes(Optic optic, PupilGridSpecification grid)
    {
        if (GridFor(optic) is not { } scope) return null;
        if (scope.Grid != grid)
        {
            scope.Discard();
            scope.Grid = grid;
            scope.Nodes = WavefrontEngine.CreatePupilSamples(grid);
        }
        return scope.Nodes;
    }

    internal static void SelectMtfBand(Optic optic, IReadOnlyList<Wavelength> bands, int index)
    {
        if (GridFor(optic) is not { } scope) return;
        if (index == 0) scope.Discard();
        scope.Bands = bands;
        scope.Band = index;
    }

    private static MtfGrid? GridFor(Optic optic) => CurrentGrid.Value is { } scope &&
        scope.Owner == Environment.CurrentManagedThreadId && ReferenceEquals(scope.Optic, optic)
        && ReferenceEquals(scope.Session, AnalysisGpuSession.Current) ? scope : null;

    // WavefrontEngine projects all hits before requesting the next band.
    // Reuse storage only, clearing blocked and failed rays as well as hits.
    private static PupilHit[] EmptyPupil(Optic optic, IReadOnlyList<PupilSample> points)
    {
        if (PreviousSchedule.Value || GridFor(optic) is not { Bands: not null } scope
            || !ReferenceEquals(scope.Nodes, points)) return new PupilHit[points.Count];
        if (scope.Scratch is null || scope.Scratch.Length != points.Count)
            return scope.Scratch = new PupilHit[points.Count];
        Array.Clear(scope.Scratch);
        return scope.Scratch;
    }

    private static MtfGrid? SharedLaunches(Optic optic, IReadOnlyList<PupilSample> points, bool aiming)
    {
        bool uniform = optic.Apodization is null or UniformApodization || !PreviousSchedule.Value
            && optic.Apodization is ZemaxApodization { Type: ZemaxApodizationType.Uniform };
        if (aiming || !uniform || GridFor(optic) is not { } scope
            || !ReferenceEquals(scope.Nodes, points)) return null;
        return scope;
    }
}

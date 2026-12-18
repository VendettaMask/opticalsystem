using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Phase;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class OptimizationService
{
    public IReadOnlyList<ConstructionHologramDto> GetConstructionHolograms()
    {
        lock (Gate) return Runtime.CurrentOptic.SurfaceGroup.Items.Skip(1).SkipLast(1)
            .Where(surface => ConstructedHologramPhaseProfile.Planar(surface))
            .Select(surface =>
            {
                var profile = (surface.InteractionModel as DiffractivePhaseInteractionModel)?.Profile as ConstructedHologramPhaseProfile;
                return new ConstructionHologramDto(surface.Number, surface.Label, profile is not null,
                    profile?.FirstSystemName, profile?.SecondSystemName, profile?.Order ?? 1);
            }).ToArray();
    }
    public async Task BindConstructionHologramAsync(int surfaceNumber, string firstPath, string secondPath, int order, long expectedRevision,
        CancellationToken cancellationToken = default)
    {
        var first = await WorkbenchRuntime.ReadDocumentAsync(firstPath, cancellationToken).ConfigureAwait(false);
        var second = await WorkbenchRuntime.ReadDocumentAsync(secondPath, cancellationToken).ConfigureAwait(false);
        if (first.Configurations.Count != 1 || second.Configurations.Count != 1 || first.NonSequentialDocument is not null || second.NonSequentialDocument is not null)
            throw new ArgumentException("全息构建光路必须为单配置顺序镜头。");
        var profile = new ConstructedHologramPhaseProfile(first.ActiveOptic, second.ActiveOptic, order);
        cancellationToken.ThrowIfCancellationRequested();
        lock (Gate)
        {
            if (expectedRevision != Workspace.Revision) throw new InvalidOperationException("工程已变化，请重新打开全息构建光路。");
            var configurations = Runtime.CreateMeritConfigurationContext().Configurations;
            var targets = configurations.Select(optic =>
            {
                var surface = optic.SurfaceGroup.Items.FirstOrDefault(s => s.Number == surfaceNumber);
                if (surface is null || surfaceNumber <= 0 || surfaceNumber >= optic.SurfaceGroup.Items.Count - 1 || !ConstructedHologramPhaseProfile.Planar(surface))
                    throw new NotSupportedException("全息构建光路需要每个配置中存在对应的实际平面。");
                return (Optic: optic, Surface: surface);
            }).ToArray();
            if (targets.All(t => t.Surface.InteractionModel is DiffractivePhaseInteractionModel { Profile: ConstructedHologramPhaseProfile old }
                && old.FirstConstructionJson == profile.FirstConstructionJson && old.SecondConstructionJson == profile.SecondConstructionJson && old.Order == order)) return;
            MutateTransactional(WorkspaceChangeCategory.Surface, () =>
            {
                Runtime.CaptureCurrentState();
                foreach (var target in targets)
                {
                    target.Surface.InteractionModel = new DiffractivePhaseInteractionModel(profile, target.Surface.IsReflective);
                    target.Optic.InvalidateRayTraceCache(); target.Optic.SurfaceGroup.Renumber();
                }
                Runtime.NotifyMeritContextChanged();
            });
        }
    }
}

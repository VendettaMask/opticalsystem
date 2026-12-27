using System.Runtime.CompilerServices;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class OptimizationService
{
    private sealed record Preview(long Revision, long Generation, int Active, DesignComparison Result);
    // The UI owns the preview lifetime. Never accept a reconstructed DTO as a prescription.
    private readonly ConditionalWeakTable<DesignReviewDto, Preview> _previews = new();

    public IReadOnlyList<DesignGlassTargetDto> GetDesignGlassTargets()
    {
        lock (Gate)
        {
            var optic = Runtime.CurrentOptic;
            return DesignAdvisor.GlassSurfaces(optic).Select(n => new DesignGlassTargetDto(n,
                optic.SurfaceGroup.Items[n].MaterialAfter.Name)).ToArray();
        }
    }

    public async Task<DesignReviewDto> CompareDesignsAsync(DesignRequestDto request,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        LoadedOpticalDocument document;
        CancellationTokenSource linked;
        long revision, generation;
        lock (Gate)
        {
            revision = Workspace.Revision;
            generation = Workspace.DocumentGeneration;
            document = Runtime.CaptureDocument();
            linked = Workspace.LinkDocumentToken(cancellationToken);
        }
        using (linked)
        {
            var result = await Task.Run(() =>
            {
                var table = new MultiConfiguration(document.Configurations, document.BrokenLinks,
                    document.OperandRows, document.OperandVariables, document.OperandPickups);
                return DesignAdvisor.Compare(table, new(request.GlassSurface, request.Candidates,
                    request.Iterations, request.RefocusLimitMm, request.MaxDepartureMicrons, request.MaxFocalChangePercent,
                    request.StandardGlassOnly, request.MaximumRelativeCost, request.MinimumTransmissionPercent,
                    request.RequireThermalData, request.AdjustCurvatures, request.SupplierList), progress, linked.Token);
            }, linked.Token).ConfigureAwait(false);
            static DesignGlassDto? Glass(GlassEvidence? g) => g is null ? null : new(g.Name, g.IndexD, g.Abbe,
                g.TransmissionPercent, g.Status, g.MeltFrequency, g.Cost, g.Alpha, g.DnDt, g.Stock, g.Quote);
            var rows = result.Candidates.Select(c => new DesignOptionDto(c.Surface, c.Original, Glass(c.Glass),
                c.BeforeOptimization, c.Rms, c.GainPercent, c.FocusShift, c.FocalChangePercent, c.Departure,
                c.Slope, c.Sensitivity, c.A4, c.A6, c.FrontRadius, c.BackRadius, c.Score)).ToArray();
            var review = new DesignReviewDto(result.OriginalRms, result.ReferenceRms, result.Configurations,
                result.Eligible, result.TrialCount, Glass(result.OriginalGlass), Array.AsReadOnly(rows), result.Exclusions);
            lock (Gate)
            {
                linked.Token.ThrowIfCancellationRequested();
                if (Workspace.Revision != revision || Workspace.DocumentGeneration != generation)
                    throw new InvalidOperationException("处方已变化，请重新比较。");
                _previews.Add(review, new(revision, generation, document.ActiveConfigurationIndex, result));
            }
            return review;
        }
    }

    public void ApplyDesign(DesignReviewDto review, int candidateIndex)
    {
        ArgumentNullException.ThrowIfNull(review);
        if (!_previews.TryGetValue(review, out var preview))
            throw new InvalidOperationException("处方已变化，请重新比较。");
        if ((uint)candidateIndex >= (uint)preview.Result.Candidates.Count)
            throw new ArgumentOutOfRangeException(nameof(candidateIndex));
        var candidate = preview.Result.Candidates[candidateIndex];
        Workspace.MutateTransactional(WorkspaceChangeCategory.Optimization, () =>
        {
            if (Workspace.Revision != preview.Revision || Workspace.DocumentGeneration != preview.Generation)
                throw new InvalidOperationException("处方已变化，请重新比较。");
            var m = candidate.Prescription;
            var computed = new LoadedOpticalDocument(m.Configurations[preview.Active], m.Configurations, preview.Active,
                m.BrokenLinks, Runtime.CurrentNonSequentialDocument.Clone(), m.OperandRows, m.OperandVariables, m.OperandPickups);
            Runtime.CommitComputedDocument(computed, "已应用选中的光学方案。");
        }, refreshAutomaticSemiDiameters: false);
        _previews.Remove(review);
    }
}

using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.NonSequential;

namespace OpticalSystemDesign.Application.Services;

internal sealed partial class NonSequentialDocumentService
{
    public Task<ZemaxNscImportResult> InspectZemaxNscAsync(string path, CancellationToken cancellationToken = default) =>
        Task.Run(() => ZemaxNonSequentialReader.Read(path, cancellationToken), cancellationToken);

    public Task<ZemaxNscMeritResult> EvaluateOriginalMeritAsync(CancellationToken cancellationToken = default)
    {
        lock (Gate)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var document = Runtime.CurrentNonSequentialDocument.Clone();
            var materials = Runtime.CurrentOptic.Materials.CreateSnapshot();
            return Task.Run(() => ZemaxNscMeritEvaluator.Evaluate(document, materials, cancellationToken), cancellationToken);
        }
    }

    public void ApplyZemaxNscImport(ZemaxNscImportResult result, string expectedSceneIdentity) =>
        ReplaceImport(result.CanApply ? result.Document! : throw new InvalidOperationException("导入包含未解决的语义或资产问题，不能应用为追迹场景。"), expectedSceneIdentity);

    public void OpenZemaxNscDocument(ZemaxNscImportResult result, string expectedSceneIdentity, bool sourceEdit = false) =>
        ReplaceImport(result.OpenDocument(), expectedSceneIdentity, sourceEdit);

    private void ReplaceImport(NonSequentialDocument document, string expectedSceneIdentity, bool sourceEdit = false) =>
        MutateTransactional(WorkspaceChangeCategory.NonSequential, () =>
        {
            if (expectedSceneIdentity != NonSequentialSceneHasher.Compute(Runtime.CurrentNonSequentialDocument, Runtime.CurrentOptic.Materials))
                throw new InvalidOperationException("检查期间场景或材料已改变，请重新检查导入。");
            ValidateMaterials(document);
            var status = document.ZemaxSource is { } source
                ? $"已打开 {source.FileName} · {source.Design.Objects.Count} 个源文件对象"
                : "已导入 Zemax NSC 场景。";
            if (sourceEdit && document.ZemaxSource?.Design.Mode == "SEQ" &&
                Runtime.CurrentOptic.SurfaceGroup.Items.Any(s => s.Geometry is Core.Geometries.MixedGroupGeometry))
                Runtime.UpdateMixedSource(document, status);
            else Runtime.ReplaceNonSequentialDocument(document, status);
        });
}

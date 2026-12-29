using System.Collections.ObjectModel;
using System.Globalization;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Serialization;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Tolerancing;
using ContractMeritFunctionPreset = OpticalSystemDesign.Application.Contracts.MeritFunctionPreset;

namespace OpticalSystemDesign.Application.Runtime;

public partial class WorkbenchRuntime
{
    public bool Undo()
    {
        var current = CaptureDocument();
        if (!_undoRedo.TryUndo(current, out var previous))
        {
            return false;
        }

        ReplaceDocumentState(previous!);
        SetStatus("撤销完成。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public bool Redo()
    {
        var current = CaptureDocument();
        if (!_undoRedo.TryRedo(current, out var next))
        {
            return false;
        }

        ReplaceDocumentState(next!);
        SetStatus("重做完成。");
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    public static async Task SaveOpticAsync(
        Optic optic,
        string path,
        CancellationToken cancellationToken = default)
    {
        await SaveDocumentAsync(
            new LoadedOpticalDocument(optic, new[] { optic }, 0),
            path,
            cancellationToken).ConfigureAwait(false);
    }

    public static async Task SaveDocumentAsync(
        LoadedOpticalDocument document,
        string path,
        CancellationToken cancellationToken = default)
    {
        ValidateDocumentExtension(path);
        if (!IsStarOptProjectPath(path) && document.Configurations.Count > 1)
            throw new NotSupportedException("多配置工程需要 STAROPT 工程格式；此格式只能导出活动镜头，不能完整保存工程。");
        if (!IsStarOptProjectPath(path) && document.OperandRows is { Count: > 0 })
            throw new NotSupportedException("多配置操作数行表需要 STAROPT 工程格式；此格式不能保留行表引用。");
        if (IsStarOptProjectPath(path))
        {
            await StarOptProjectStore.SaveAsync(
                new StarOptProjectDocument(
                    document.Configurations,
                    document.ActiveConfigurationIndex,
                    document.BrokenLinks,
                    document.NonSequentialDocument, document.OperandRows, document.OperandVariables, document.OperandPickups),
                path,
                cancellationToken).ConfigureAwait(false);
        }
        else if (IsNativeJsonPath(path))
        {
            RejectLossyNonSequentialExport(document, path);
            await OpticJsonStore.SaveAsync(document.ActiveOptic, path, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            RejectLossyNonSequentialExport(document, path);
            var text = OpticalFormatCatalog.Export(document.ActiveOptic, Path.GetExtension(path));
            await BoundedFile.WriteAllTextAtomicAsync(
                path,
                text,
                BoundedFile.MaximumOpticalDocumentBytes,
                "Optical document",
                cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task SaveAsync(string path, CancellationToken cancellationToken = default)
    {
        await SaveDocumentAsync(CaptureDocument(), path, cancellationToken).ConfigureAwait(false);

        SetStatus($"已保存 {Path.GetFileName(path)}。");
    }

    public void NotifySaved(string path, bool includesCurrentRevision = true)
    {
        SetStatus(includesCurrentRevision
            ? $"已保存 {Path.GetFileName(path)}。"
            : $"已保存 {Path.GetFileName(path)} 的较早版本，当前修改尚未保存。");
    }

    public static async Task<Optic> ReadOpticAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        return (await ReadDocumentAsync(path, cancellationToken).ConfigureAwait(false)).ActiveOptic;
    }

    public static async Task<LoadedOpticalDocument> ReadDocumentAsync(
        string path,
        CancellationToken cancellationToken = default)
    {
        ValidateDocumentExtension(path);
        if (IsStarOptProjectPath(path) ||
            await StarOptProjectStore.HasMagicAsync(path, cancellationToken).ConfigureAwait(false))
        {
            var project = await StarOptProjectStore.LoadAsync(path, cancellationToken).ConfigureAwait(false);
            return FromStarOptProject(project);
        }

        if (IsNativeJsonPath(path))
        {
            var optic = await OpticJsonStore.LoadAsync(path, cancellationToken).ConfigureAwait(false);
            return new LoadedOpticalDocument(optic, new[] { optic }, 0);
        }

        if (Path.GetExtension(path).Equals(".zmx", StringComparison.OrdinalIgnoreCase))
        {
            var imported = await new ZemaxZmxImporter()
                .ImportConfigurationSetFileAsync(path, cancellationToken, openNonSequential: true)
                .ConfigureAwait(false);
            return new LoadedOpticalDocument(
                imported.ActiveOptic,
                imported.Configurations,
                imported.ActiveConfigurationIndex,
                NonSequentialDocument: imported.NonSequentialDocument,
                BrokenLinks: imported.BrokenLinks,
                OperandRows: imported.OperandRows,
                OperandVariables: imported.OperandVariables,
                OperandPickups: imported.OperandPickups);
        }

        var text = await BoundedFile.ReadAllTextAsync(
            path,
            BoundedFile.MaximumOpticalDocumentBytes,
            "Optical document",
            cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var loaded = OpticalFormatCatalog.Import(text, Path.GetExtension(path));
        return new LoadedOpticalDocument(loaded, new[] { loaded }, 0);
    }

    internal static LoadedOpticalDocument FromStarOptProject(StarOptProjectDocument project) => new(
        project.Configurations[project.ActiveConfigurationIndex],
        project.Configurations,
        project.ActiveConfigurationIndex,
        project.BrokenLinks,
        project.NonSequentialDocument, project.OperandRows, project.OperandVariables, project.OperandPickups);

    public async Task LoadAsync(string path, CancellationToken cancellationToken = default)
    {
        var document = await ReadDocumentAsync(path, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        ApplyLoadedDocument(document, path);
    }

    public void ApplyLoadedOptic(Optic optic, string path)
    {
        ApplyLoadedDocument(new LoadedOpticalDocument(optic, new[] { optic }, 0), path);
    }

    public void ApplyLoadedDocument(LoadedOpticalDocument document, string path)
    {
        _undoRedo.Clear();
        ReplaceDocumentState(document);
        var configurationSummary = _multiConfiguration.Configurations.Count > 1
            ? $"，{_multiConfiguration.Configurations.Count} 个配置"
            : string.Empty;
        var variableWarnings = _multiConfiguration.Configurations.SelectMany(optic => optic.ImportVariableWarnings).Distinct(StringComparer.Ordinal).ToArray();
        SetStatus($"已打开 {Path.GetFileName(path)}（{FormatNameForPath(path)}{configurationSummary}）。"
            + (variableWarnings.Length == 0 ? "" : $" 有 {variableWarnings.Length} 条变量导入诊断，未映射项不会参与优化。{variableWarnings[0]}"));
        OpticLoaded?.Invoke(this, EventArgs.Empty);
    }

    internal void ExecuteTransactionalEdit(Action action)
    {
        ArgumentNullException.ThrowIfNull(action);
        var initialDocument = CaptureDocument();
        var initialUndoState = _undoRedo.CreateCheckpoint();
        var initialStatus = Status;
        try
        {
            action();
        }
        catch
        {
            ReplaceDocumentState(initialDocument);
            _undoRedo.RestoreCheckpoint(initialUndoState);
            SetStatus(initialStatus);
            throw;
        }
    }

    private void ReplaceDocumentState(LoadedOpticalDocument document)
    {
        _surfaceKeys = document.SurfaceKeys;
        _multiConfiguration = new MultiConfiguration(document.Configurations, document.BrokenLinks, document.OperandRows, document.OperandVariables, document.OperandPickups);
        _activeConfigurationIndex = Math.Clamp(
            document.ActiveConfigurationIndex,
            0,
            _multiConfiguration.Configurations.Count - 1);
        CurrentOptic = _multiConfiguration.Configurations[_activeConfigurationIndex].Clone();
        _nonSequentialDocument = (document.NonSequentialDocument
            ?? StarOptProjectStore.CreateDefaultNonSequentialDocument(CurrentOptic)).Clone();
    }

    public LoadedOpticalDocument CaptureDocument()
    {
        SyncActiveConfigurationFromCurrent();
        var configurations = _multiConfiguration.Configurations
            .Select(configuration => configuration.Clone())
            .ToArray();
        return new LoadedOpticalDocument(
            configurations[_activeConfigurationIndex],
            configurations,
            _activeConfigurationIndex,
            _multiConfiguration.BrokenLinks,
            _nonSequentialDocument.Clone(), _multiConfiguration.OperandRows.ToArray(), _multiConfiguration.OperandVariables.ToArray(), _multiConfiguration.OperandPickups.ToArray())
            { SurfaceKeys = SurfaceKeys };
    }

    internal static WorkbenchRuntime CreateComputationRuntime(LoadedOpticalDocument document)
    {
        var worker = new WorkbenchRuntime(document.ActiveOptic, document.NonSequentialDocument);
        worker.ReplaceDocumentState(document);
        return worker;
    }

    internal void CommitComputedDocument(LoadedOpticalDocument document, string status)
    {
        CaptureCurrentState();
        ReplaceDocumentState(document);
        SetStatus(status);
        SurfaceDataChanged?.Invoke(this, EventArgs.Empty);
        OpticChanged?.Invoke(this, EventArgs.Empty);
    }

    private static void RejectLossyNonSequentialExport(LoadedOpticalDocument document, string path)
    {
        if (document.NonSequentialDocument?.Objects.Count > 0)
        {
            throw new InvalidOperationException(
                $"{Path.GetExtension(path)} 格式不能保存非序列场景，请使用 STAROPT 工程格式。");
        }
    }
}

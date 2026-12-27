using System.Text.Json;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Runtime;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
using OpticalSystemDesign.Core.Multiconfig;
using OpticalSystemDesign.Core.Optimization;
using OpticalSystemDesign.Core.Phase;
using OpticalSystemDesign.Core.Services;
using OpticalSystemDesign.Core.Visualization;
using ContractAnalysisColorMap = OpticalSystemDesign.Application.Contracts.AnalysisColorMap;
using ContractAnalysisLineStyle = OpticalSystemDesign.Application.Contracts.AnalysisLineStyle;
using ContractAnalysisMarkerStyle = OpticalSystemDesign.Application.Contracts.AnalysisMarkerStyle;
using ContractAnalysisParameterDescriptor = OpticalSystemDesign.Application.Contracts.AnalysisParameterDescriptor;
using ContractAnalysisParameterKind = OpticalSystemDesign.Application.Contracts.AnalysisParameterKind;
using ContractAnalysisSeriesKind = OpticalSystemDesign.Application.Contracts.AnalysisSeriesKind;

namespace OpticalSystemDesign.Application.Services;

internal sealed class MultiConfigurationService : WorkbenchServiceBase, IMultiConfigurationService
{
    public MultiConfigurationService(WorkspaceCoordinator workspace)
        : base(workspace)
    {
    }

    public MultiConfigurationNavigationDto GetNavigationState()
    {
        lock (Gate)
        {
            var state = Runtime.GetMultiConfigurationNavigation();
            return new MultiConfigurationNavigationDto(state.Count, state.ActiveIndex);
        }
    }

    public IReadOnlyList<double> GetApertureValues()
    {
        lock (Gate)
        {
            return Runtime.CreateMeritConfigurationContext().Configurations.Select(optic => optic.Aperture.Value).ToArray();
        }
    }

    public IReadOnlyList<MultiConfigurationThicknessRowDto> GetThicknessDifferences()
    {
        lock (Gate)
        {
            var configurations = Runtime.CreateMeritConfigurationContext().Configurations;
            if (configurations.Count < 2) return [];
            var surfaces = configurations.Select(optic => optic.SurfaceGroup.Items.ToDictionary(surface => surface.Number)).ToArray();
            return surfaces[0].Keys.Where(number => number > 0 && surfaces.All(items => items.ContainsKey(number)))
                .Select(number => new MultiConfigurationThicknessRowDto(number, surfaces.Select(items => items[number].Thickness).ToArray()))
                .Where(row => row.Values.All(double.IsFinite) && row.Values.Distinct().Skip(1).Any())
                .OrderBy(row => row.SurfaceNumber).ToArray();
        }
    }

    public IReadOnlyList<MultiConfigurationOperandRowDto> GetOperandRows()
    {
        lock (Gate)
        {
            var context = Runtime.CreateMeritConfigurationContext();
            var variables = Runtime.GetMultiConfigurationVariables().ToHashSet();
            var pickups = Runtime.GetMultiConfigurationPickups().ToDictionary(p => (p.ConfigurationIndex, p.Operand));
            var rowNumbers = context.OperandRows.Select((row, index) => (row, index)).ToDictionary(p => p.row, p => p.index + 1);
            (bool ExtraData, int? Number) Field(MultiConfigurationOperand row)
            {
                if (row.Kind != MultiConfigurationOperandKind.ShapeCoefficient || row.Parameter is null) return default;
                try { return SurfaceShapeParameters.ZemaxVariableField(context.Configurations[0].SurfaceGroup.Items[row.SurfaceNumber], row.Parameter); }
                catch (NotSupportedException) { return default; }
            }
            return context.OperandRows.Select((row, index) => new MultiConfigurationOperandRowDto(index + 1,
                (MultiConfigurationParameterKind)row.Kind, row.SurfaceNumber, row.IsNumeric ? context.Configurations.Select(row.Read).ToArray() : [],
                context.Configurations.Select((_, configuration) => variables.Contains(new(configuration, row))).ToArray(),
                context.Configurations.Select((_, configuration) => pickups.TryGetValue((configuration, row), out var pickup)
                    ? new MultiConfigurationPickupDto(rowNumbers[pickup.SourceOperand], pickup.SourceConfigurationIndex, pickup.Scale, pickup.Offset, pickup.Thermal) : null).ToArray(), row.Parameter)
            {
                TextValues = row.IsNumeric ? null : context.Configurations.Select(row.ReadText).ToArray(),
                Units = row.IsSystemParameter ? context.Configurations.Select(optic => row.Kind switch
                {
                    MultiConfigurationOperandKind.Temperature => "°C",
                    MultiConfigurationOperandKind.Pressure => "atm",
                    MultiConfigurationOperandKind.ChipZone or MultiConfigurationOperandKind.MechanicalSemiDiameter => "mm",
                    MultiConfigurationOperandKind.Wavelength => "µm",
                    MultiConfigurationOperandKind.FieldX or MultiConfigurationOperandKind.FieldY =>
                        optic.FieldDefinition == FieldDefinitionKind.Angle ? "°" : "mm",
                    _ => ""
                }).ToArray() : null,
                ParameterNumber = Field(row).Number,
                IsExtraData = Field(row).ExtraData
            }).ToArray();
        }
    }

    public void ReplaceOperandRows(IReadOnlyList<MultiConfigurationOperandBindingDto> rows, long expectedRevision) =>
        MutateTransactional(WorkspaceChangeCategory.Configuration, () =>
        {
            if (expectedRevision != Workspace.Revision) throw new InvalidOperationException("工程已变化，请刷新多配置行表后重试。");
            Runtime.ReplaceMultiConfigurationOperands(rows.Select(row => new MultiConfigurationOperand(
                (MultiConfigurationOperandKind)row.Kind, row.SurfaceNumber, row.Parameter)).ToArray());
        });

    public void PasteOperandValues(int oneBasedRow, MultiConfigurationOperandRowDto source, long expectedRevision) =>
        PasteOperandValues([(oneBasedRow, source)], expectedRevision);

    public void PasteOperandValues(IReadOnlyList<(int Row, MultiConfigurationOperandRowDto Source)> changes, long expectedRevision) =>
        MutateTransactional(WorkspaceChangeCategory.Configuration, () =>
        {
            if (expectedRevision != Workspace.Revision) throw new InvalidOperationException("工程已变化，请刷新多配置行表后重试。");
            var rows = GetOperandRows();
            var targets = new HashSet<int>();
            if (changes.Count == 0 || changes.Any(change =>
                change.Row < 1 || change.Row > rows.Count || !targets.Add(change.Row)
                || !rows[change.Row - 1].CanPasteValuesFrom(change.Source)))
                throw new InvalidOperationException("无法将所复制的值粘贴到此配置行。");
            Runtime.PasteMultiConfigurationOperandValues(changes);
        });

    public void SetOperandValue(int oneBasedRow, int configurationIndex, double value, long expectedRevision) =>
        MutateTransactional(WorkspaceChangeCategory.Configuration, () =>
        {
            if (expectedRevision != Workspace.Revision) throw new InvalidOperationException("工程已变化，请刷新多配置行表后重试。");
            Runtime.SetMultiConfigurationOperandValue(oneBasedRow, configurationIndex, value);
        });

    public void SetOperandVariable(int oneBasedRow, int configurationIndex, bool enabled, long expectedRevision) =>
        MutateTransactional(WorkspaceChangeCategory.Configuration, () =>
        {
            if (expectedRevision != Workspace.Revision) throw new InvalidOperationException("工程已变化，请刷新多配置行表后重试。");
            Runtime.SetMultiConfigurationOperandVariable(oneBasedRow, configurationIndex, enabled);
        });

    public void SetOperandTextValue(int oneBasedRow, int configurationIndex, string value, long expectedRevision) =>
        MutateTransactional(WorkspaceChangeCategory.Configuration, () =>
        {
            if (expectedRevision != Workspace.Revision) throw new InvalidOperationException("工程已变化，请刷新多配置行表后重试。");
            Runtime.SetMultiConfigurationOperandTextValue(oneBasedRow, configurationIndex, value);
        });

    public void SetOperandPickup(int oneBasedRow, int configurationIndex, MultiConfigurationPickupDto? pickup, long expectedRevision) =>
        MutateTransactional(WorkspaceChangeCategory.Configuration, () =>
        {
            if (expectedRevision != Workspace.Revision) throw new InvalidOperationException("工程已变化，请刷新多配置行表后重试。");
            if (pickup is null) Runtime.ClearMultiConfigurationOperandPickup(oneBasedRow, configurationIndex);
            else Runtime.SetMultiConfigurationOperandPickup(oneBasedRow, configurationIndex, pickup.SourceRow, pickup.SourceConfigurationIndex, pickup.Scale, pickup.Offset, pickup.Thermal);
        });

    public IReadOnlyList<MultiConfigurationRowDto> GetRows()
    {
        lock (Gate)
        {
            return Runtime.GetMultiConfigurationRows().Select(row => new MultiConfigurationRowDto(
                row.Index,
                row.Name,
                row.Active,
                row.SurfaceCount,
                row.TotalTrack,
                row.EffectiveFocalLength)).ToArray();
        }
    }

    public void MakeThermal(int count, double minimum, double maximum, bool retainExisting, bool sortBySurface, long expectedRevision) =>
        MutateTransactional(WorkspaceChangeCategory.Configuration, () =>
        {
            if (expectedRevision != Workspace.Revision) throw new InvalidOperationException("工程已变化，请刷新多配置行表后重试。");
            Runtime.MakeThermal(count, minimum, maximum, retainExisting, sortBySurface);
        });

    public int Add() => MutateTransactional(
        WorkspaceChangeCategory.Configuration,
        Runtime.AddMultiConfiguration);

    public void Activate(int configurationIndex)
    {
        Workspace.CancelDocumentTasks();
        MutateTransactional(
            WorkspaceChangeCategory.Configuration,
            () => Runtime.ActivateMultiConfiguration(configurationIndex));
    }

    public void SetThickness(int configurationIndex, int surfaceNumber, double thickness, long? expectedRevision = null) => MutateTransactional(
        WorkspaceChangeCategory.Configuration,
        () =>
        {
            if (expectedRevision.HasValue && expectedRevision != Workspace.Revision)
                throw new InvalidOperationException("工程已变化，请刷新多配置行表后重试。");
            Runtime.SetMultiConfigurationThickness(configurationIndex, surfaceNumber, thickness);
        });
}

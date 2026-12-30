using System.Collections.ObjectModel;
using System.Globalization;
using OpticalSystemDesign.Application.Contracts;
using OpticalSystemDesign.Application.Formatting;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;
using OpticalSystemDesign.Core.Apertures;
using OpticalSystemDesign.Core.Apodization;
using OpticalSystemDesign.Core.Backend;
using OpticalSystemDesign.Core.Coatings;
using OpticalSystemDesign.Core.Coordinates;
using OpticalSystemDesign.Core.Domain;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Geometries;
using OpticalSystemDesign.Core.Interactions;
using OpticalSystemDesign.Core.Materials;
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
    private double EvaluateToleranceCriterion(
        IReadOnlyList<MeritOperandDefinition> definitions)
    {
        return EvaluateToleranceCriterionCore(CurrentOptic, definitions);
    }

    private static double EvaluateToleranceCriterionCore(
        Optic optic,
        IReadOnlyList<MeritOperandDefinition> definitions)
    {
        var evaluations = MeritFunctionCatalog.EvaluateAll(optic, definitions);
        var contribution = 0.0;
        var requestedWeight = 0.0;
        var includedWeight = 0.0;
        for (var index = 0; index < definitions.Count; index++)
        {
            var definition = definitions[index];
            if (!definition.Enabled || Math.Abs(definition.Weight) <= 0)
            {
                continue;
            }

            var weight = Math.Abs(definition.Weight);
            requestedWeight += weight;
            var evaluation = evaluations[index];
            if (!string.IsNullOrEmpty(evaluation.Error)
                || !double.IsFinite(evaluation.Value)
                || !double.IsFinite(evaluation.Contribution))
            {
                continue;
            }

            contribution += evaluation.Contribution;
            includedWeight += weight;
        }

        return double.IsFinite(contribution)
            && requestedWeight > 1e-15
            && includedWeight > 1e-15
            ? Math.Sqrt(Math.Max(0, contribution * requestedWeight / includedWeight))
            : double.PositiveInfinity;
    }

    private static IOptimizationVariable AsphereCoefficientVariable(
        Optic optic,
        ToleranceOperandDto operand)
    {
        var coefficientIndex = operand.ParameterIndex - 1;
        double Getter() => Coefficients(FindSurface(optic, operand.SurfaceNumber))[coefficientIndex];
        void Setter(double value)
        {
            var surface = FindSurface(optic, operand.SurfaceNumber);
            var coefficients = Coefficients(surface).ToArray();
            coefficients[coefficientIndex] = value;
            surface.Geometry = surface.Geometry switch
            {
                EvenAsphereGeometry even =>
                    new EvenAsphereGeometry(even.Base.Radius, even.Base.Conic, coefficients),
                OddAsphereGeometry odd =>
                    new OddAsphereGeometry(odd.Base.Radius, odd.Base.Conic, coefficients),
                ForbesQGeometry forbes =>
                    new ForbesQGeometry(
                        forbes.Base.Radius,
                        forbes.Base.Conic,
                        forbes.NormalizationRadius,
                        coefficients),
                _ => throw new NotSupportedException("The selected surface has no supported asphere parameters.")
            };
        }

        _ = Getter();
        return new DelegateVariable(
            ToleranceOperandName(operand),
            Getter,
            Setter,
            -1e12,
            1e12,
            Math.Max(1e-12, ToleranceStep(operand)));
    }

    internal static IReadOnlyList<double> Coefficients(OpticalSurface surface) => surface.Geometry switch
    {
        EvenAsphereGeometry even => even.Coefficients,
        OddAsphereGeometry odd => odd.Coefficients,
        ForbesQGeometry forbes => forbes.QCoefficients,
        _ => throw new NotSupportedException("The selected surface has no supported asphere parameters.")
    };

    private void SyncSurfacePositionsPreservingDecenter()
    {
        var z = 0.0;
        for (var index = 0; index < Surfaces.Count; index++)
        {
            var surface = Surfaces[index];
            var coordinate = surface.CoordinateSystem;
            surface.CoordinateSystem = coordinate with
            {
                Origin = coordinate.Origin with { Z = z }
            };
            if (index != 0 || !ObjectConjugate.IsInfinite(surface))
            {
                z += surface.Thickness;
            }
        }
    }

    private static double ToleranceStep(ToleranceOperandDto operand) =>
        Math.Max(Math.Abs(operand.Minimum), Math.Abs(operand.Maximum)) / 5.0;

    internal static string ToleranceOperandName(ToleranceOperandDto operand)
    {
        var code = operand.Kind switch
        {
            ToleranceOperandKind.Radius => "TRAD",
            ToleranceOperandKind.Thickness => "TTHI",
            ToleranceOperandKind.Conic => "TCON",
            ToleranceOperandKind.DecenterX => "TSDX",
            ToleranceOperandKind.DecenterY => "TSDY",
            ToleranceOperandKind.TiltX => "TSTX",
            ToleranceOperandKind.TiltY => "TSTY",
            ToleranceOperandKind.ElementDecenterX => "TEDX",
            ToleranceOperandKind.ElementDecenterY => "TEDY",
            ToleranceOperandKind.ElementTiltX => "TETX",
            ToleranceOperandKind.ElementTiltY => "TETY",
            ToleranceOperandKind.AsphereCoefficient => "TPAR",
            ToleranceOperandKind.CoatingMultiplier => "TCMU",
            ToleranceOperandKind.CoatingIndexOffset => "TCIO",
            ToleranceOperandKind.CoatingExtinctionOffset => "TCEO",
            ToleranceOperandKind.InverseParameter => "TPAI",
            ToleranceOperandKind.ParameterCompensator => "CPAR",
            ToleranceOperandKind.RefractiveIndex => "TIND",
            ToleranceOperandKind.AbbeNumber => "TABB",
            ToleranceOperandKind.Compensator => "COMP",
            ToleranceOperandKind.FringePower => "TFRN",
            ToleranceOperandKind.FringeIrregularity => "TIRR",
            ToleranceOperandKind.FringeZernikeIrregularity => "TEXI",
            ToleranceOperandKind.StandardZernikeIrregularity => "TEZI",
            ToleranceOperandKind.IsoPower => "ISOA",
            ToleranceOperandKind.IsoIrregularityPv => "ISOB",
            ToleranceOperandKind.IsoRotationalIrregularityPv => "ISOC",
            ToleranceOperandKind.IsoIrregularityRms => "ISOD",
            _ => operand.Kind.MechanicalCode() ?? operand.Kind.ToString()
        };
        var location = operand.Kind.IsElementRange()
            ? $"面 {operand.SurfaceNumber}-{operand.EndSurfaceNumber}"
            : operand.Kind == ToleranceOperandKind.Compensator && operand.ParameterIndex != 0
                ? $"面 {operand.SurfaceNumber} {(operand.ParameterIndex == 1 ? "曲率" : "二次曲面常数")}"
            : operand.Kind.CoatingParameter().HasValue ? $"面 {operand.SurfaceNumber} 膜层 {operand.ParameterIndex}"
            : operand.Kind.UsesParameter()
                ? $"面 {operand.SurfaceNumber} 参数 {operand.ParameterIndex}"
                : $"面 {operand.SurfaceNumber}";
        if (operand.Kind == ToleranceOperandKind.Thickness && operand.EndSurfaceNumber >= 0
            && operand.EndSurfaceNumber != operand.SurfaceNumber)
            location += $" → {operand.EndSurfaceNumber}";
        if (operand.Kind.IsRoll()) location += $"  支点面 {operand.ParameterIndex}";
        else if (operand.MechanicalPivot != default) location += $"  MPVT {(int)operand.MechanicalPivot}";
        if (operand.Kind.IsElementRange())
            location += $"  #{operand.Index}";
        return $"{code}  {location}"
            + (string.IsNullOrWhiteSpace(operand.Comment) ? string.Empty : $"  {operand.Comment}");
    }
}

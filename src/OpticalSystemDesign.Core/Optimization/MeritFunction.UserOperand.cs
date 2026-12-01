namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    private sealed partial class OrderedMeritEvaluationContext
    { public Dictionary<Optic, Dictionary<int, double>> UserOperandReturnSlots { get; } = new(); }

    private static double EvaluateUserOperand(Optic optic, MeritOperandDefinition definition, OrderedMeritEvaluationContext? context)
    {
        var program = ZemaxIntegerParameter(definition, 0, 0); var data = ZemaxIntegerParameter(definition, 1, 0);
        if (program is < 0 or > 99 || data is < 0 or > 1000) throw new ArgumentOutOfRangeException(nameof(definition), "UDOC requires program 0..99 and Data 0..1000.");
        if (data == 0)
        {
            var services = context?.Configurations.EvaluationServices ?? throw new InvalidOperationException("UDOC requires a locally bound program and the application's native API host.");
            var arguments = Enumerable.Range(0, 4).Select(index => FiniteParameter(definition, index, 0)).ToArray();
            var timeout = IntegerDataParameter(definition, 4, 0);
            var returned = services.EvaluateUserOperand(optic, program, arguments, timeout);
            if (!returned.TryGetValue(0, out var result) || returned.Any(pair => pair.Key is < 0 or > 1000 || !double.IsFinite(pair.Value)))
                throw new InvalidOperationException("UDOC returned an invalid result array.");
            if (!context!.UserOperandReturnSlots.TryGetValue(optic, out var slots)) context.UserOperandReturnSlots.Add(optic, slots = new());
            foreach (var pair in returned) slots[pair.Key] = pair.Value;
            return result;
        }
        if (context is not null && context.UserOperandReturnSlots.TryGetValue(optic, out var previous) && previous.TryGetValue(data, out var stored)) return stored;
        throw new InvalidOperationException("UDOC Data>0 requires an earlier successful Data=0 result for the same lens in this evaluation.");
    }
}

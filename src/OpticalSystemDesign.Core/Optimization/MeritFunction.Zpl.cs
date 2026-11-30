namespace OpticalSystemDesign.Core.Optimization;

public static partial class MeritFunctionCatalog
{
    private sealed partial class OrderedMeritEvaluationContext
    {
        // The documented return array belongs to the lens, not to a macro number.
        // It is deliberately fresh for each evaluation, never a cross-candidate cache.
        public Dictionary<Optic, Dictionary<int, double>> ZplReturnSlots { get; } = new();
    }

    private static double EvaluateZplMacro(Optic optic, MeritOperandDefinition definition, OrderedMeritEvaluationContext? context)
    {
        var number = ZemaxIntegerParameter(definition, 0, 0); var data = ZemaxIntegerParameter(definition, 1, 0);
        if (number is < 0 or > 99 || data is < 0 or > 50) throw new ArgumentOutOfRangeException(nameof(definition), "ZPLM requires Mac# 0..99 and Data 0..50.");
        if (data == 0)
        {
            var macros = optic.MeritAnalysisContext?.ZplMacros;
            if (macros is null || !macros.Any(macro => macro.Number == number))
                throw new InvalidOperationException($"Load ZPL{number:00}.ZPL into the project before evaluating ZPLM.");
            var macro = macros.Single(macro => macro.Number == number);
            var arguments = Enumerable.Range(0, 6).Select(index => FiniteParameter(definition, index, 0)).ToArray();
            var returned = ZplMeritProgram.Compile(macro.Source).Execute(optic, arguments);
            if (!returned.TryGetValue(0, out var value)) throw new InvalidOperationException("This macro did not write OPTRETURN 0.");
            if (context is not null)
            {
                if (!context.ZplReturnSlots.TryGetValue(optic, out var slots)) context.ZplReturnSlots.Add(optic, slots = new());
                foreach (var item in returned) slots[item.Key] = item.Value;
            }
            return value;
        }
        if (context is not null && context.ZplReturnSlots.TryGetValue(optic, out var previous) && previous.TryGetValue(data, out var stored)) return stored;
        throw new InvalidOperationException("ZPLM Data>0 requires this slot to have been written by an earlier successful Data=0 call for the same lens in this evaluation.");
    }
}

namespace OpticalSystemDesign.Core.Optimization;

public sealed partial class ZplMeritProgram
{
    private const int MaximumArrayCells = 262_144;
    private static string BoundedString(string text) => text.Length <= 360 ? text
        : throw new ArgumentException("ZPL strings may contain at most 360 characters.");

    private sealed record StringLiteral(string Text) : Expression
    { public override Value Read(Execution state) { state.Tick(); return new(Text: BoundedString(Text)); } }
    private sealed record DynamicOperandCode(Expression Name) : Expression
    { public override Value Read(Execution state) { state.Tick(); return new(Operand: ValidateOperand(Name.Read(state).String)); } }
    private sealed record ArrayElement(string Name, IReadOnlyList<Expression> Indices) : Expression
    { public override Value Read(Execution state) { state.Tick(); return new(state.Array(Name).Values[state.Array(Name).Offset(Indices.Select(index => Integer(index.Read(state).Number)).ToArray())]); } }
    private sealed record ArrayAssignment(int Line, ArrayElement Target, Expression Value) : Statement(Line)
    {
        public override void Run(Execution state)
        {
            var array = state.Array(Target.Name);
            var offset = array.Offset(Target.Indices.Select(index => Integer(index.Read(state).Number)).ToArray());
            var value = Value.Read(state).Number;
            array.Values[offset] = array.Integers ? Integer(value) : value;
        }
    }
    private sealed record DeclareArray(int Line, string Name, bool Integers, IReadOnlyList<Expression> Dimensions) : Statement(Line)
    {
        public override void Run(Execution state)
        {
            var dimensions = Dimensions.Select(expression => Integer(expression.Read(state).Number)).ToArray();
            if (dimensions.Any(size => size <= 0)) throw new ArgumentException("ZPL array dimensions must be positive.");
            long count = 1;
            foreach (var size in dimensions) { count *= size; if (count > MaximumArrayCells) throw new ArgumentException("ZPL array exceeds the cell budget."); }
            if (state.Arrays.ContainsKey(Name) || state.Variables.ContainsKey(Name)) throw new ArgumentException("ZPL array name is already in use.");
            if (state.Arrays.Values.Sum(array => (long)array.Values.Length) + count > MaximumArrayCells) throw new ArgumentException("ZPL arrays exceed the total cell budget.");
            state.Arrays.Add(Name, new(dimensions, Integers, new double[(int)count]));
        }
    }
    private sealed record ReleaseArray(int Line, string Name) : Statement(Line)
    { public override void Run(Execution state) { if (!state.Arrays.Remove(Name)) throw new ArgumentException("RELEASE requires a declared array."); } }

    private sealed record NumericArray(int[] Dimensions, bool Integers, double[] Values)
    {
        public int Offset(int[] indices)
        {
            if (indices.Length != Dimensions.Length) throw new ArgumentException("ZPL array rank differs from its declaration.");
            var offset = 0;
            for (var i = 0; i < indices.Length; i++)
            {
                if (indices[i] < 1 || indices[i] > Dimensions[i]) throw new ArgumentOutOfRangeException(nameof(indices), "ZPL arrays use one-based indices.");
                offset = checked(offset * Dimensions[i] + indices[i] - 1);
            }
            return offset;
        }
    }
    private sealed partial class Execution
    {
        public Dictionary<string, NumericArray> Arrays { get; } = new(StringComparer.OrdinalIgnoreCase);
        public NumericArray Array(string name) => Arrays.TryGetValue(name, out var array) ? array
            : throw new ArgumentException($"ZPL array '{name}' has not been declared.");
        public void Assign(string name, Value value)
        {
            if (ActiveCounters.Contains(name)) throw new ArgumentException("Changing an active FOR counter is not supported.");
            if (Arrays.ContainsKey(name)) throw new ArgumentException("An array cannot be assigned as a scalar.");
            if (name.EndsWith('$')) _ = BoundedString(value.String);
            else if (value.Text is not null) throw new ArgumentException("ZPL string variables require a trailing '$'.");
            Variables[name] = value;
        }
    }
    private static readonly IReadOnlyDictionary<string, int> StringArities = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
    {
        ["$QUOTE"] = 0,
        ["$TAB"] = 0,
        ["$NEWLINE"] = 0,
        ["$LENSNAME"] = 0,
        ["$GLASS"] = 1,
        ["$UNITS"] = 0,
        ["$LEFTSTRING"] = 2,
        ["$RIGHTSTRING"] = 2,
        ["$GETSTRING"] = 2,
        ["$GETSTRINGC"] = 2,
        ["$STR"] = 1
    };
    private sealed record StringFunction(string Name, IReadOnlyList<Expression> Arguments) : Expression
    {
        public override Value Read(Execution state)
        {
            state.Tick(); var values = Arguments.Select(argument => argument.Read(state)).ToArray();
            string Part(bool right)
            {
                var text = values[0].String; var size = Integer(values[1].Number);
                if (size is < 0 or > 360) throw new ArgumentOutOfRangeException(nameof(Arguments));
                return right ? text.PadLeft(size)[^size..] : text.PadRight(size)[..size];
            }
            string Token(bool comma)
            {
                var tokens = comma ? values[0].String.Split(',') : values[0].String.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var index = Integer(values[1].Number);
                if (index < 1) throw new ArgumentOutOfRangeException(nameof(Arguments));
                return index > tokens.Length ? "" : tokens[index - 1];
            }
            var text = Name switch
            {
                "$QUOTE" => "\"",
                "$TAB" => "\t",
                "$NEWLINE" => "\n",
                "$LENSNAME" => state.Optic.Name,
                "$STR" => state.Format.Render(values[0].Number),
                "$LEFTSTRING" => Part(false),
                "$RIGHTSTRING" => Part(true),
                "$GETSTRING" => Token(false),
                "$GETSTRINGC" => Token(true),
                "$GLASS" => state.Optic.SurfaceGroup.Items.FirstOrDefault(surface => surface.Number == Integer(values[0].Number))?.MaterialAfter.Name
                    ?? throw new ArgumentOutOfRangeException(nameof(Arguments), "ZPL surface does not exist."),
                "$UNITS" => state.Optic.LensLengthUnit switch { Domain.LensLengthUnit.Millimeter => "MM", Domain.LensLengthUnit.Centimeter => "CM", Domain.LensLengthUnit.Inch => "IN", Domain.LensLengthUnit.Meter => "M", _ => throw new NotSupportedException("Lens unit is not supported by $UNITS.") },
                _ => throw new NotSupportedException(Name)
            };
            return new(Text: BoundedString(text));
        }
    }
}

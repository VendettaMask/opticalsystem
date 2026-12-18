namespace OpticalSystemDesign.Core.Optimization;

public sealed partial class ZplMeritProgram
{
    private sealed record Jump(int Line, string Destination) : Statement(Line)
    { public override void Run(Execution state) => throw new InvalidOperationException("GOTO requires compiled control flow."); }
    private sealed record Label(int Line, string Name) : Statement(Line)
    { public override void Run(Execution state) { } }
    private sealed record CallSubroutine(int Line, string Name) : Statement(Line)
    { public override void Run(Execution state) => throw new InvalidOperationException("GOSUB requires compiled control flow."); }
    private sealed record ReturnSubroutine(int Line) : Statement(Line)
    { public override void Run(Execution state) => throw new InvalidOperationException("RETURN requires compiled control flow."); }
    private sealed record Instruction(int Line, Action<Machine> Execute);
    private sealed record ForFrame(int Start, int End, int Depth, string Counter, double Stop, double Step)
    { public double Value { get; set; } }

    /// <summary>Linear instructions give LABEL/GOTO the same destinations inside and outside blocks.
    /// Each evaluation owns its call/loop frames; no interpreter state is shared across candidates.</summary>
    private sealed class CompiledCode
    {
        public List<Instruction> Instructions { get; } = new();
        private readonly Dictionary<string, int> _labels = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _subroutines = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(bool Call, string Name)> _references = new();
        private int Position => Instructions.Count;
        private void Emit(int line, Action<Machine> action) => Instructions.Add(new(line, action));
        public static CompiledCode Create(IReadOnlyList<Statement> main, IReadOnlyDictionary<string, IReadOnlyList<Statement>> subroutines)
        {
            var code = new CompiledCode(); code.Lower(main);
            if (subroutines.Count > 0)
                code.Emit(main.LastOrDefault()?.Line ?? 1, _ => throw new InvalidOperationException("Main macro reached SUB without END."));
            foreach (var pair in subroutines)
            {
                code._subroutines.Add(pair.Key, code.Position); code.Lower(pair.Value);
                code.Emit(pair.Value.LastOrDefault()?.Line ?? 1, _ => throw new InvalidOperationException("Subroutine reached its end without RETURN."));
            }
            foreach (var reference in code._references)
                if (!(reference.Call ? code._subroutines : code._labels).ContainsKey(reference.Name))
                    throw new ArgumentException($"ZPL {(reference.Call ? "subroutine" : "label")} '{reference.Name}' does not exist.");
            return code;
        }
        private void Lower(IReadOnlyList<Statement> statements)
        {
            foreach (var statement in statements)
            {
                switch (statement)
                {
                    case Conditional condition:
                        {
                            var otherwise = 0; var end = 0;
                            Emit(condition.Line, machine => { if (condition.Condition.Read(machine.State).Number == 0) machine.Pc = otherwise; });
                            Lower(condition.True); Emit(condition.Line, machine => machine.Pc = end);
                            otherwise = Position; Lower(condition.False); end = Position; break;
                        }
                    case Loop loop:
                        {
                            var start = Position; var end = 0;
                            Emit(loop.Line, machine =>
                            {
                                var first = loop.Start.Read(machine.State).Number; var last = loop.Stop.Read(machine.State).Number;
                                var step = loop.Increment.Read(machine.State).Number;
                                if (step == 0 || first < last && step < 0 || first > last && step > 0)
                                    throw new ArgumentException("FOR requires a nonzero increment toward its stop value.");
                                if (!machine.State.ActiveCounters.Add(loop.Counter)) throw new ArgumentException("An active FOR counter cannot be reused.");
                                machine.Frames.Add(new(start, end, machine.Depth, loop.Counter, last, step) { Value = first });
                                machine.State.Variables[loop.Counter] = new(first);
                            });
                            var test = Position;
                            Emit(loop.Line, machine =>
                            {
                                var frame = machine.Frame(start);
                                if (frame.Step > 0 ? frame.Value > frame.Stop : frame.Value < frame.Stop)
                                { machine.Remove(frame); machine.Pc = end; }
                            });
                            Lower(loop.Body);
                            Emit(loop.Line, machine =>
                            {
                                var frame = machine.Frame(start); var next = Finite(frame.Value + frame.Step);
                                if (next == frame.Value) throw new ArgumentException("FOR cannot advance at this floating-point scale.");
                                frame.Value = next; machine.State.Variables[frame.Counter] = new(next); machine.Pc = test;
                            });
                            end = Position; break;
                        }
                    case Label label:
                        if (_labels.Count >= 300 || !_labels.TryAdd(label.Name, Position)) throw new ArgumentException("Duplicate LABEL or more than 300 labels.");
                        Emit(label.Line, _ => { }); break;
                    case Jump jump:
                        _references.Add((false, jump.Destination));
                        Emit(jump.Line, machine => machine.Jump(_labels[jump.Destination])); break;
                    case CallSubroutine call:
                        _references.Add((true, call.Name));
                        Emit(call.Line, machine => machine.Call(_subroutines[call.Name])); break;
                    case ReturnSubroutine:
                        Emit(statement.Line, machine => machine.Return()); break;
                    default: Emit(statement.Line, machine => statement.Run(machine.State)); break;
                }
            }
        }
    }
    private sealed class Machine(CompiledCode code, Execution state)
    {
        public Execution State { get; } = state;
        public int Pc { get; set; }
        private readonly Stack<int> _returns = new();
        public int Depth => _returns.Count;
        public List<ForFrame> Frames { get; } = new();
        public ForFrame Frame(int start) => Frames.LastOrDefault(frame => frame.Start == start && frame.Depth == Depth)
            ?? throw new InvalidOperationException("GOTO entered a FOR body without executing its FOR instruction.");
        public void Remove(ForFrame frame) { Frames.Remove(frame); State.ActiveCounters.Remove(frame.Counter); }
        public void Jump(int destination)
        {
            foreach (var frame in Frames.Where(frame => frame.Depth == Depth && (destination <= frame.Start || destination >= frame.End)).ToArray()) Remove(frame);
            Pc = destination;
        }
        public void Call(int destination)
        {
            if (Depth >= 100) throw new InvalidOperationException("ZPL subroutine nesting exceeds 100 levels.");
            _returns.Push(Pc); Pc = destination;
        }
        public void Return()
        {
            if (Depth == 0) throw new InvalidOperationException("RETURN has no active GOSUB.");
            foreach (var frame in Frames.Where(frame => frame.Depth == Depth).ToArray()) Remove(frame);
            Pc = _returns.Pop();
        }
        public void Run()
        {
            while (Pc < code.Instructions.Count)
            {
                State.Tick(); var instruction = code.Instructions[Pc++];
                try { instruction.Execute(this); }
                catch (EndProgram) { return; }
                catch (Exception exception) when (exception is ArgumentException or ArithmeticException or InvalidOperationException or NotSupportedException)
                { throw new InvalidOperationException($"ZPL line {instruction.Line}: {exception.Message}", exception); }
            }
        }
    }
    private sealed partial class Execution
    { public HashSet<string> ActiveCounters { get; } = new(StringComparer.OrdinalIgnoreCase); }
}

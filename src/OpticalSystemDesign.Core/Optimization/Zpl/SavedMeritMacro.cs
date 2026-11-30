namespace OpticalSystemDesign.Core.Optimization;

/// <summary>Portable source for a numbered ZPLnn.ZPL merit macro; no filesystem lookup during evaluation.</summary>
public sealed record SavedMeritMacro(int Number, string Source)
{
    public void Validate()
    {
        if (Number is < 0 or > 99) throw new ArgumentException("ZPL macro number must be 0..99.");
        if (string.IsNullOrWhiteSpace(Source)) throw new ArgumentException("The macro source cannot be empty.");
        try { ZplMeritProgram.Compile(Source); }
        catch (Exception exception) when (exception is NotSupportedException or ArithmeticException)
        { throw new ArgumentException(exception.Message, exception); }
    }
}

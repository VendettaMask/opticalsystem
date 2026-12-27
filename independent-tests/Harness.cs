namespace IndependentAcceptance;

internal sealed class CheckFailedException(string message) : Exception(message);

internal static class Check
{
    public static void True(bool condition, string what)
    {
        if (!condition) throw new CheckFailedException(what);
    }

    public static void Near(double expected, double actual, double tolerance, string what)
    {
        if (!double.IsFinite(actual) || Math.Abs(expected - actual) > tolerance)
            throw new CheckFailedException(
                $"{what}: expected {expected:R}, actual {actual:R}, |diff| {(double.IsFinite(actual) ? Math.Abs(expected - actual) : double.NaN):E3}, tolerance {tolerance:E3}");
    }

    public static void RelativeNear(double expected, double actual, double relativeTolerance, string what)
    {
        var scale = Math.Max(1d, Math.Max(Math.Abs(expected), Math.Abs(actual)));
        Near(expected, actual, relativeTolerance * scale, what);
    }

    public static void InRange(double value, double minimum, double maximum, string what)
    {
        if (!(value >= minimum && value <= maximum))
            throw new CheckFailedException($"{what}: {value:R} is outside [{minimum:R}, {maximum:R}]");
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new CheckFailedException($"{what}: expected {expected}, actual {actual}");
    }

    public static void Throws<TException>(Action action, string what) where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }
        catch (Exception error)
        {
            throw new CheckFailedException(
                $"{what}: expected {typeof(TException).Name}, got {error.GetType().Name}: {error.Message}");
        }
        throw new CheckFailedException($"{what}: expected {typeof(TException).Name}, but no exception was thrown");
    }
}

internal sealed record IndependentTestCase(string Id, string Title, string Why, Action Body);

internal static class TestPaths
{
    public static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "OpticalSystemDesign.slnx")))
            directory = directory.Parent;
        return directory?.FullName ?? throw new CheckFailedException("repository root not found");
    }
}

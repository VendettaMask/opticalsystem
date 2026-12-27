using System.Diagnostics;

namespace IndependentAcceptance;

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--list")
        {
            foreach (var test in TestCatalog.All)
                Console.WriteLine($"{test.Id}\t{test.Title}");
            return 0;
        }

        var filter = args.Length == 0 ? null : args[0];
        var selected = TestCatalog.All
            .Where(test => filter is null || test.Id.Contains(filter, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        if (selected.Length == 0)
        {
            Console.Error.WriteLine($"No test matches '{filter}'.");
            return 2;
        }

        Console.WriteLine($"Independent acceptance checks - {selected.Length} selected");
        var passed = 0;
        var failed = 0;
        var total = Stopwatch.StartNew();
        foreach (var test in selected)
        {
            var timer = Stopwatch.StartNew();
            try
            {
                test.Body();
                timer.Stop();
                passed++;
                Console.WriteLine($"PASS  {test.Id}  ({timer.ElapsedMilliseconds} ms)  {test.Title}");
            }
            catch (Exception error)
            {
                timer.Stop();
                failed++;
                Console.WriteLine($"FAIL  {test.Id}  ({timer.ElapsedMilliseconds} ms)  {test.Title}");
                Console.WriteLine($"      {error.GetType().Name}: {error.Message}");
                if (error is not CheckFailedException)
                    Console.WriteLine(error.StackTrace);
            }
        }

        total.Stop();
        Console.WriteLine($"SUMMARY passed={passed} failed={failed} total={selected.Length} elapsed={total.Elapsed.TotalSeconds:F1}s");
        return failed == 0 ? 0 : 1;
    }
}

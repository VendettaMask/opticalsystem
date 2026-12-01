using OpticalSystemDesign.Core.Extensions;
using OpticalSystemDesign.Core.Optimization;

// Native API example. Compile/publish this program separately, then explicitly bind it
// to a UDOC program number. It runs against the host's detached evaluation candidate.
var mode = args.FirstOrDefault() ?? "query";
await using var session = await UserOperandSession.ConnectAsync();
if (mode == "hang") { await Task.Delay(Timeout.InfiniteTimeSpan); return; }
if (mode == "no-results") return;
if (mode == "recursive") { await session.EvaluateAsync(new() { Type = "UDOC" }); return; }

var initial = await session.GetSystemAsync();
if (mode == "mutate")
{
    await session.SetSurfaceRadiusAsync(1, initial.Surfaces[1].Radius * 1.1);
    await session.SetSurfaceThicknessAsync(1, initial.Surfaces[1].Thickness + 1);
}
var system = await session.GetSystemAsync();
var focal = await session.EvaluateAsync(new MeritOperandDefinition { Type = "EFFL", ZemaxIntegerParameters = [0, 1] });
var results = new Dictionary<int, double>
{
    [0] = mode == "radius" ? system.Surfaces[1].Radius : focal,
    [1] = system.Surfaces[1].Radius,
    [2] = initial.Surfaces[1].Radius,
    [3] = session.Arguments.Sum(),
    [1000] = system.Surfaces[1].Thickness
};
if (mode == "missing-slot") results.Remove(1000);
await session.PublishResultsAsync(results);
if (mode == "partial-failure") Environment.Exit(7);

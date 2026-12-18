using OpticalSystemDesign.Core.Raytrace;
using OpticalSystemDesign.Core.Services;

namespace OpticalSystemDesign.Core.NonSequential;

/// <summary>Bounded, deterministic display selection. Never changes propagated rays, powers or the sink.</summary>
public sealed class NonSequentialBranchDisplaySample
{
    public const int MaximumCapacity = 1_000_000;

    private readonly int _capacity;
    private readonly Dictionary<Guid, int> _sourceOrder;
    private readonly Dictionary<Key, Group> _groups = [];
    private readonly HashSet<Guid?> _sources = [];
    private long _seen;
    private int _waterLevel;
    private bool _balanced;
    public long MatchedBranchCount => _seen;
    public int SourceCount => _sources.Count;

    public NonSequentialBranchDisplaySample(int capacity, IEnumerable<Guid> sourceOrder)
    {
        if (capacity is < 1 or > MaximumCapacity) throw new ArgumentOutOfRangeException(nameof(capacity));
        ArgumentNullException.ThrowIfNull(sourceOrder);
        _capacity = capacity; _sourceOrder = sourceOrder.Distinct().Select((id, i) => (id, i)).ToDictionary(p => p.id, p => p.i);
    }

    public void Add(NonSequentialRayBranch branch)
    {
        ArgumentNullException.ThrowIfNull(branch); ComputationCancellation.ThrowIfCancellationRequested();
        var index = _seen++; _sources.Add(branch.SourceObjectId);
        var wave = branch.WavelengthNanometers > 0 ? branch.WavelengthNanometers : branch.Segments.FirstOrDefault()?.WavelengthNanometers ?? 0;
        var key = new Key(branch.SourceObjectId, BitConverter.DoubleToInt64Bits(wave));
        var created = false;
        if (!_groups.TryGetValue(key, out var group))
        {
            var rank = Rank(key);
            if (_groups.Count == _capacity)
            {
                var worst = _groups.Values.MaxBy(g => g.Rank)!;
                // Once a stratum is excluded it cannot re-enter as the cutoff only decreases.
                if (rank.CompareTo(worst.Rank) >= 0) return;
                _groups.Remove(worst.Key);
            }
            group = new(key, rank); _groups.Add(key, group); created = true;
        }
        group.Seen++;
        var candidate = new Candidate(index, branch);
        if (_seen <= _capacity)
        {
            group.Capacity++; group.Offer(candidate); return;
        }
        if (created || !_balanced || group.Seen <= _waterLevel + 1) Rebalance();
        group.Offer(candidate);
    }

    public IReadOnlyList<NonSequentialRayBranch> Branches() =>
        _groups.Values.SelectMany(g => g.Items.UnorderedItems.Select(p => p.Element)).OrderBy(p => p.Index).Select(p => p.Branch).ToArray();

    private void Rebalance()
    {
        // Water filling gives every source/wavelength equal room, returning unused room to other strata.
        // Counts only increase. A stratum whose quota grows has therefore retained all its earlier candidates.
        var lo = 0; var hi = _capacity;
        while (lo < hi)
        {
            var mid = lo + (hi - lo + 1) / 2; long used = 0;
            foreach (var g in _groups.Values) used += Math.Min(g.Seen, mid);
            if (used <= _capacity) lo = mid; else hi = mid - 1;
        }
        _waterLevel = lo; var remaining = _capacity;
        foreach (var g in _groups.Values) { g.Capacity = (int)Math.Min(g.Seen, lo); remaining -= g.Capacity; }
        foreach (var g in _groups.Values.OrderBy(g => g.Rank))
        { if (remaining == 0) break; if (g.Seen > g.Capacity) { g.Capacity++; remaining--; } }
        foreach (var g in _groups.Values) while (g.Items.Count > g.Capacity) g.Items.Dequeue();
        _balanced = true;
    }

    private (ulong Hash, int Source, long Wave, string Fallback) Rank(Key key)
    {
        var source = key.Source is { } id ? _sourceOrder.GetValueOrDefault(id, int.MaxValue) : -1;
        var fallback = source == int.MaxValue ? key.Source!.Value.ToString("N") : "";
        ulong code = unchecked((ulong)source);
        foreach (var c in fallback) code = Mix(code ^ c);
        return (Mix(code ^ Mix(unchecked((ulong)key.Wave))), source, key.Wave, fallback);
    }
    private static ulong Mix(ulong x)
    { unchecked { x += 0x9e3779b97f4a7c15; x = (x ^ (x >> 30)) * 0xbf58476d1ce4e5b9; x = (x ^ (x >> 27)) * 0x94d049bb133111eb; return x ^ (x >> 31); } }
    private readonly record struct Key(Guid? Source, long Wave);
    private sealed record Candidate(long Index, NonSequentialRayBranch Branch)
    {
        // Complete terminal paths contain their full prefix; split-parent stubs are secondary display candidates.
        public (int Stub, ulong Hash, long Index) Priority => (Branch.TerminationReason == NonSequentialTerminationReason.Split ? 1 : 0, Mix(unchecked((ulong)Index)), Index);
    }
    private sealed class Group(Key key, (ulong Hash, int Source, long Wave, string Fallback) rank)
    {
        public Key Key { get; } = key;
        public (ulong Hash, int Source, long Wave, string Fallback) Rank { get; } = rank;
        public long Seen;
        public int Capacity;
        public PriorityQueue<Candidate, (int Stub, ulong Hash, long Index)> Items { get; } = new(
            Comparer<(int Stub, ulong Hash, long Index)>.Create((a, b) => b.CompareTo(a)));
        public void Offer(Candidate candidate)
        {
            if (Capacity == 0) return;
            if (Items.Count < Capacity) { Items.Enqueue(candidate, candidate.Priority); return; }
            if (candidate.Priority.CompareTo(Items.Peek().Priority) < 0) Items.DequeueEnqueue(candidate, candidate.Priority);
        }
    }
}

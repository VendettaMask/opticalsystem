using OpticalSystemDesign.Core.Materials;

namespace OpticalSystemDesign.Tests;

public sealed class SpectralValueCacheTests
{
    [Fact]
    public void CacheIsBoundedAndKeepsExactAdjacentWavelengthAndSignedZeroKeys()
    {
        var cache = new SpectralValueCache();
        cache.Store(550, 1.5);
        cache.Store(Math.BitIncrement(550), 1.6);
        cache.Store(0d, 2);
        cache.Store(-0d, 3);
        Assert.True(cache.TryGet(550, out var ordinary)); Assert.Equal(1.5, ordinary);
        Assert.True(cache.TryGet(Math.BitIncrement(550), out var adjacent)); Assert.Equal(1.6, adjacent);
        Assert.True(cache.TryGet(0d, out var positive)); Assert.Equal(2, positive);
        Assert.True(cache.TryGet(-0d, out var negative)); Assert.Equal(3, negative);
        for (var wave = 400; wave < 420; wave++) cache.Store(wave, wave * .001);
        Assert.Equal(SpectralValueCache.Capacity, cache.Count);
        Assert.False(cache.TryGet(550, out _));
        cache.Store(550, 1.5);
        Assert.True(cache.TryGet(550, out ordinary)); Assert.Equal(1.5, ordinary);
    }

    [Fact]
    public void CatalogResultsMatchFreshImmutableModelsAcrossEvictionAndConcurrentWavelengths()
    {
        var coefficients = new[] { 2.25, .01, .001, .00001, .000001, .0000001 };
        CatalogGlassMaterial Create() => new("same name", "test", "zemax formula 1", 300, 1200, coefficients,
            extinctionWavelengthsNanometers: [400, 800], extinctionCoefficients: [.01, .03]);
        var material = Create();
        var wavelengths = Enumerable.Range(0, 24).Select(i => 410d + i * 15).ToArray();
        var expected = wavelengths.Select(w => (Index: Create().RefractiveIndex(w), Extinction: Create().ExtinctionCoefficient(w))).ToArray();
        Parallel.For(0, 1000, i =>
        {
            var index = i % wavelengths.Length;
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected[index].Index),
                BitConverter.DoubleToInt64Bits(material.RefractiveIndex(wavelengths[index])));
            Assert.Equal(BitConverter.DoubleToInt64Bits(expected[index].Extinction),
                BitConverter.DoubleToInt64Bits(material.ExtinctionCoefficient(wavelengths[index])));
        });
        coefficients[0] = 4;
        Assert.Equal(expected[0].Index, material.RefractiveIndex(wavelengths[0]));
        Assert.NotEqual(expected[0].Index, Create().RefractiveIndex(wavelengths[0]));
        Assert.Same(material, material.Clone());
    }
}

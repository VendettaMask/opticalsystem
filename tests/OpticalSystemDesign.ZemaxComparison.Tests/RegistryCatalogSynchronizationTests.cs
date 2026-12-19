using OpticalSystemDesign.Application.Services;
using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.Analysis;

namespace OpticalSystemDesign.ZemaxComparison.Tests;

public sealed class RegistryCatalogSynchronizationTests
{
    [Fact]
    public void EveryCurrentCoreAnalysisHasAnExplicitValidationDisposition()
    {
        Assert.Equal(new AnalysisCatalog(new Optic()).Names.Order(),
            AnalysisComparisonRegistry.Entries.Select(e => e.CanonicalAnalysisKey).Order());
        Assert.Equal(SupportStatus.AdapterNotImplemented, AnalysisComparisonRegistry.Get("Interferogram").Support);
        var pst = AnalysisComparisonRegistry.Get("Non-Sequential PST Scan");
        Assert.Equal("NonSequential", pst.Mode);
        Assert.Equal(SupportStatus.WorkbenchOnly, pst.Support);
        Assert.Null(pst.ZemaxAnalysisType);
    }

    [Theory]
    [InlineData("GRIN Profile", "GrinProfile")]
    [InlineData("Fiber Coupling", "FiberCouplingSettings")]
    [InlineData("Physical Optics Propagation", "PhysicalOpticsPropagation")]
    [InlineData("Paraxial Gaussian Beam Data", "ParaxialGaussianBeam")]
    [InlineData("Surface Sag Table", "SagTable")]
    [InlineData("Surface Phase Slope Cross Section", "SurfacePhaseSlopeCross")]
    [InlineData("Transmission vs. Wavelength", "TransmissionvsWavelength")]
    public void CatalogIdentitiesWithoutValidatedAdaptersDoNotClaimParity(string key, string nativeId)
    {
        var entry = AnalysisComparisonRegistry.Get(key);
        Assert.Equal(nativeId, entry.ZemaxAnalysisType);
        Assert.Equal(SupportStatus.AdapterNotImplemented, entry.Support);
        Assert.Empty(AnalysisComparisonRegistry.NativeOnly([nativeId]));
    }

    [Fact]
    public void HistoricalCoreKeysDoNotRestoreRetiredDesktopAnalyses()
    {
        Assert.Equal("Zernike", AnalysisComparisonRegistry.Get("Zernike").CanonicalAnalysisKey);
        Assert.True(WorkbenchAnalysisCatalog.IsRetiredAnalysis("Zernike"));
        Assert.False(WorkbenchAnalysisCatalog.TryGetDescriptor("Zernike", out _));
        Assert.Equal(SupportStatus.Comparable, AnalysisComparisonRegistry.Get("MTF").Support);
    }
}

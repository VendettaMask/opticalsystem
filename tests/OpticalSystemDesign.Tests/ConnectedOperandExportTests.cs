using OpticalSystemDesign.Core;
using OpticalSystemDesign.Core.FileIO;
using OpticalSystemDesign.Core.Optimization;

namespace OpticalSystemDesign.Tests;

public sealed class ConnectedOperandExportTests
{
    [Theory]
    [InlineData("GBSD")]
    [InlineData("GBSP")]
    [InlineData("GBSR")]
    [InlineData("GBSS")]
    [InlineData("GBSW")]
    [InlineData("BIOC")]
    [InlineData("BIOD")]
    [InlineData("GPRT")]
    [InlineData("GPRX")]
    [InlineData("GPRY")]
    [InlineData("GAOI")]
    [InlineData("GPSX")]
    [InlineData("GPSY")]
    [InlineData("GPIM")]
    [InlineData("RGLA")]
    [InlineData("DISC")]
    [InlineData("POWF")]
    [InlineData("POWP")]
    [InlineData("POPD")]
    [InlineData("POPI")]
    [InlineData("FICP")]
    [InlineData("ZPLM")]
    public void TextCannotSilentlyDropUnverifiedLocalMeritColumns(string code)
    {
        var optic = Optic.CreateCookeTriplet(); optic.MeritFunctionOperands.Add(new()
        {
            Type = code,
            // GAOI has two additional data slots; an incomplete legacy tail remains opaque.
            ZemaxDataParameters = code is "GAOI" or "POWP" or "ZPLM" ? [0, 0, 0, 0, .1, .2] : [0, 0, .1, .2]
        });
        Assert.Contains("STAROPT", Assert.Throws<NotSupportedException>(() => OpticalFormatCatalog.Export(optic, ".zmx")).Message);
        var copy = Optic.FromSnapshot(optic.ToSnapshot());
        Assert.False(Assert.Single(copy.MeritFunctionOperands).CompatibilityOnly);
        Assert.Equal(code, Assert.Single(copy.MeritFunctionOperands).Type);
    }
}

using CyberNalar.Domain.Imports;

namespace CyberNalar.Tests.Domain;

public class SupportLevelsTests
{
    [Theory]
    [InlineData("L0", "not recognized")]
    [InlineData("L1", "generic SARIF")]
    [InlineData("L2", "partial or profiled")]
    [InlineData("L3", "full")]
    public void EveryLevelHasADescription(string level, string expected)
    {
        var text = SupportLevels.Describe(level);
        Assert.StartsWith(level + ", " + expected, text);
    }

    [Fact]
    public void UnknownLevelIsSaidToBeUnknown() => Assert.Equal("Support level unknown.", SupportLevels.Describe(null));
}

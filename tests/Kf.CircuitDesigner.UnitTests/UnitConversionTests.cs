using Kf.CircuitDesigner.Core.Shared.Units;
using Xunit;

namespace Kf.CircuitDesigner.UnitTests;

public sealed class UnitConversionTests
{
    [Fact]
    public void SpeedAndGConversions_AreAccurate()
    {
        Assert.Equal(108.0, UnitConversions.MpsToKmh(30.0), precision: 6);
        Assert.Equal(30.0, UnitConversions.KmhToMps(108.0), precision: 6);
        Assert.Equal(1.0, UnitConversions.Mps2ToG(UnitConversions.StandardGravityMps2), precision: 9);
    }
}

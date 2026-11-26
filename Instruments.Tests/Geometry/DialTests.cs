using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Geometry;

public sealed class DialTests
{
    [Theory]
    [InlineData(0, -10, 0)]
    [InlineData(10, 0, 90)]
    [InlineData(0, 10, 180)]
    [InlineData(-10, 0, 270)]
    [InlineData(10, -10.5, 45)]
    public void Click_on_the_dial_reads_clockwise_from_the_top(double dx, double dyDown, double expected) =>
        Assert.Equal(expected, Dial.AngleAt(dx, dyDown, SnapStep.Fifteen).Degrees, 9);

    [Fact]
    public void PointAt_is_the_inverse()
    {
        (double x, double y) = Dial.PointAt(Deg(90), 10);
        Near(10, x);
        Near(0, y);
    }
}

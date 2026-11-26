using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Geometry;

public sealed class PipeFrameTests
{
    [Fact]
    public void Angle_convention_0_up_90_right_looking_downstream()
    {
        PipeFrame pipe = Pipe(Vec3.UnitX);
        Near(Vec3.UnitZ, pipe.Radial(Deg(0)));
        Near(-Vec3.UnitY, pipe.Radial(Deg(90))); // looking along +X with Z up, right is −Y
        Near(-Vec3.UnitZ, pipe.Radial(Deg(180)));
        Near(Vec3.UnitY, pipe.Radial(Deg(270)));
    }

    [Fact]
    public void Vertical_pipe_takes_north_as_up()
    {
        PipeFrame pipe = Pipe(Vec3.UnitZ);
        Near(Vec3.UnitY, pipe.Up);
        Near(-Vec3.UnitX, pipe.Right); // Z × Y
    }

    [Fact]
    public void Sloped_skewed_pipe_gets_an_orthonormal_frame_with_up_upwards()
    {
        PipeFrame pipe = Pipe(new Vec3(1, 0.55, 0.35));
        Near(0, pipe.Up.Dot(pipe.Axis));
        Near(0, pipe.Right.Dot(pipe.Axis));
        Near(0, pipe.Up.Dot(pipe.Right));
        Near(1, pipe.Up.Length);
        Assert.True(pipe.Up.Z > 0);
    }

    [Fact]
    public void Zero_length_pipe_is_a_failure() =>
        Assert.Equal("pipe.direction", Fails(PipeFrame.Create(Vec3.Zero, Vec3.Zero, 30)).Code);

    [Fact]
    public void Branch_at_45_leans_along_the_pipe()
    {
        PipeFrame pipe = Pipe(Vec3.UnitX);
        double s = Math.Sqrt(0.5);
        Near(new Vec3(s, 0, s), pipe.Branch(Deg(0), Inclination.FortyFive, AlongPipe.Downstream));
        Near(new Vec3(-s, 0, s), pipe.Branch(Deg(0), Inclination.FortyFive, AlongPipe.Upstream));
        Near(Vec3.UnitZ, pipe.Branch(Deg(0), Inclination.Normal, AlongPipe.Upstream));
    }

    [Fact]
    public void AngleOf_reads_a_world_direction_back()
    {
        PipeFrame pipe = Pipe(new Vec3(1, 0.55, 0.35));
        Assert.Equal(Deg(250).Degrees, pipe.AngleOf(pipe.Radial(Deg(250))).Value.Degrees, 9);
        Assert.True(pipe.AngleOf(pipe.Axis).HasNoValue);
    }
}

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

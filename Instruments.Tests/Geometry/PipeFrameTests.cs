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

public sealed class CursorAngleTests
{
    // The two scenes of the approved artifact's jig simulation (Mockup B).
    private static ViewBasis Camera(Vec3 forward, Vec3 upHint)
    {
        Vec3 f = forward.Unit();
        Vec3 right = f.Cross(upHint).Unit();
        return new ViewBasis(right, right.Cross(f), f);
    }

    private static readonly ViewBasis Iso = Camera(new Vec3(-1, 1, -0.8), Vec3.UnitZ);
    private static readonly PipeFrame IsoPipe = Pipe(new Vec3(1, 0.55, 0.35));
    private static readonly ViewBasis Plan = Camera(new Vec3(0, 0, -1), Vec3.UnitY);
    private static readonly PipeFrame PlanPipe = Pipe(new Vec3(1, 0.55, 0));

    private static ScreenOffset OnScreen(ViewBasis view, Vec3 world, double scale = 40) =>
        new(world.Dot(view.Right) * scale, world.Dot(view.Up) * scale);

    [Fact]
    public void Cursor_over_a_radial_reads_that_angle_on_a_sloped_skewed_pipe()
    {
        for (int degrees = 0; degrees < 360; degrees += 15)
        {
            CursorReading reading = CursorAngle.Read(IsoPipe, Iso, OnScreen(Iso, IsoPipe.Radial(Deg(degrees))), SnapStep.Fifteen);
            Assert.False(reading.PipeFlatOnScreen);
            Assert.Equal(degrees, reading.Angle.Degrees, 9);
        }
    }

    [Fact]
    public void Cursor_over_a_radial_reads_that_angle_on_a_pipe_running_toward_the_viewer()
    {
        PipeFrame toward = Pipe(new Vec3(-1, -0.55, -0.35));
        for (int degrees = 0; degrees < 360; degrees += 15)
        {
            CursorReading reading = CursorAngle.Read(toward, Iso, OnScreen(Iso, toward.Radial(Deg(degrees))), SnapStep.Fifteen);
            Assert.False(reading.PipeFlatOnScreen);
            Assert.Equal(degrees, reading.Angle.Degrees, 9);
        }
    }

    [Fact]
    public void Cursor_angle_snaps_to_the_step()
    {
        CursorReading reading = CursorAngle.Read(IsoPipe, Iso, OnScreen(Iso, IsoPipe.Radial(Deg(37))), SnapStep.Five);
        Assert.Equal(35, reading.Angle.Degrees, 9);
    }

    [Fact]
    public void Pipe_flat_on_screen_picks_the_visible_side_only()
    {
        // Plan view of a horizontal pipe: U (up) points at the viewer, so V' is the longer axis on screen.
        CursorReading right = CursorAngle.Read(PlanPipe, Plan, OnScreen(Plan, PlanPipe.Right), SnapStep.Five);
        CursorReading left = CursorAngle.Read(PlanPipe, Plan, OnScreen(Plan, -PlanPipe.Right), SnapStep.Five);
        Assert.True(right.PipeFlatOnScreen);
        Assert.Equal(90, right.Angle.Degrees);
        Assert.Equal(270, left.Angle.Degrees);
    }

    [Fact]
    public void Pipe_flat_in_an_elevation_picks_top_or_bottom()
    {
        // Elevation looking north at a pipe running east: U (up) is the longer axis on screen, V points into the screen.
        ViewBasis north = Camera(Vec3.UnitY, Vec3.UnitZ);
        PipeFrame east = Pipe(Vec3.UnitX);
        CursorReading above = CursorAngle.Read(east, north, new ScreenOffset(3, 20), SnapStep.Five);
        CursorReading below = CursorAngle.Read(east, north, new ScreenOffset(-3, -20), SnapStep.Five);
        Assert.True(above.PipeFlatOnScreen);
        Assert.Equal(0, above.Angle.Degrees);
        Assert.Equal(180, below.Angle.Degrees);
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

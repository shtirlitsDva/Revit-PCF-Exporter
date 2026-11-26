using Norsyn.Instruments.Geometry;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Geometry;

public sealed class ViewWindowTests
{
    // A plan view 1000 × 500 px at (100, 50) on screen showing model x 0…2000, y 0…1000.
    private static readonly ViewWindow Plan = new(100, 50, 1100, 550, new Vec3(0, 0, 0), new Vec3(2000, 1000, 0), Vec3.UnitX, Vec3.UnitY);

    [Fact]
    public void Cursor_right_of_and_above_the_pick_gives_positive_x_and_y()
    {
        // The pick at model (1000, 500) is the screen centre (600, 300).
        ScreenOffset offset = Plan.OffsetOf(new ScreenPixel(700, 250), new Vec3(1000, 500, 0)).Value;
        Near(200, offset.X); // 100 px × 2 model units per px
        Near(100, offset.Y); // 50 px up
    }

    [Fact]
    public void Outside_the_view_is_none() =>
        Assert.True(Plan.OffsetOf(new ScreenPixel(50, 300), new Vec3(1000, 500, 0)).HasNoValue);

    [Fact]
    public void Turns_the_cursor_into_the_angle_around_a_pipe_in_plan()
    {
        // A pipe running east seen from above: a cursor to the south (screen down) is its right side, 90°.
        PipeFrame east = Pipe(Vec3.UnitX, origin: new Vec3(1000, 500, 0));
        ScreenOffset offset = Plan.OffsetOf(new ScreenPixel(600, 400), east.Origin).Value;
        var plan = new ViewBasis(Vec3.UnitX, Vec3.UnitY, -Vec3.UnitZ);
        CursorReading reading = CursorAngle.Read(east, plan, offset, Norsyn.Instruments.Domain.SnapStep.Five);
        Assert.True(reading.PipeFlatOnScreen);
        Assert.Equal(90, reading.Angle.Degrees);
    }
}

using CSharpFunctionalExtensions;
using Norsyn.Instruments.Geometry;

namespace Norsyn.Instruments.Tests.Geometry;

public sealed class CursorGateTests
{
    [Fact]
    public void A_cursor_resting_where_the_pick_left_it_keeps_the_remembered_angle()
    {
        var gate = new CursorGate(new ScreenPixel(500, 300));
        Assert.False(gate.Lets(new ScreenPixel(500, 300)));
        Assert.False(gate.Lets(new ScreenPixel(502, 301))); // hand tremor inside the dead zone
        Assert.False(gate.IsOpen);
    }

    [Fact]
    public void Moving_the_cursor_opens_the_gate_for_good()
    {
        var gate = new CursorGate(new ScreenPixel(500, 300));
        Assert.True(gate.Lets(new ScreenPixel(504, 300)));
        Assert.True(gate.Lets(new ScreenPixel(500, 300))); // back at the start: still following
    }

    [Fact]
    public void Without_a_start_the_first_reading_is_the_start()
    {
        var gate = new CursorGate(Maybe<ScreenPixel>.None);
        Assert.False(gate.Lets(new ScreenPixel(10, 10)));
        Assert.False(gate.Lets(new ScreenPixel(12, 12)));
        Assert.True(gate.Lets(new ScreenPixel(10, 20)));
    }
}

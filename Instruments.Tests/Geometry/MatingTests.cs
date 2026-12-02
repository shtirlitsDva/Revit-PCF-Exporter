using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Geometry;

public sealed class MatingTests
{
    private static readonly PipeFrame East = Pipe(Vec3.UnitX);

    /// <summary>A takeoff Out connector pointing along the chain, with an X we do not control (Revit decides it).</summary>
    private static ConnectorFrame TakeoffOut(PipeFrame pipe, Angle angle, Vec3 origin)
    {
        Vec3 z = pipe.Radial(angle);
        Vec3 unknownX = new Vec3(0.3, -0.7, 0.2).RejectFrom(z).Unit();
        return new ConnectorFrame(origin, z, unknownX);
    }

    /// <summary>A part dropped in its family orientation: In connector facing down (−Z), X along +X.</summary>
    private static readonly ConnectorFrame DroppedIn = new(new Vec3(5, 5, 5), -Vec3.UnitZ, Vec3.UnitX);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(90, 0)]
    [InlineData(135, 30)]
    [InlineData(250, 90)]
    public void In_connector_lands_on_the_out_connector_facing_it(double angle, double roll)
    {
        ConnectorFrame previous = TakeoffOut(East, Deg(angle), new Vec3(100, 20, 30));
        var steps = Mating.Solve(previous, DroppedIn, RollReference.For(East, Deg(angle)), Deg(roll));
        ConnectorFrame placed = Mating.Apply(steps, DroppedIn);

        Near(previous.Origin, placed.Origin);
        Near(-previous.Z, placed.Z);
        Near(Mating.RollZeroX(previous.Z, RollReference.For(East, Deg(angle))).RotateAbout(previous.Z, Deg(roll).Radians), placed.X);
    }

    [Fact]
    public void Roll_0_gives_the_same_head_orientation_relative_to_the_pipe_at_every_angle()
    {
        ConnectorFrame AtAngle(double degrees)
        {
            ConnectorFrame previous = TakeoffOut(East, Deg(degrees), East.Radial(Deg(degrees)) * 30);
            return Mating.Apply(Mating.Solve(previous, DroppedIn, RollReference.For(East, Deg(degrees)), Angle.Zero), DroppedIn);
        }

        ConnectorFrame up = AtAngle(0), right = AtAngle(90);
        // Turning the whole "up" result 90° about the pipe axis gives the "right" result.
        Near(right.Z, up.Z.RotateAbout(East.Axis, Math.PI / 2));
        Near(right.X, up.X.RotateAbout(East.Axis, Math.PI / 2));
        Near(East.Axis, up.X); // Roll 0: X points downstream
    }

    [Fact]
    public void Part_that_already_faces_the_wrong_way_turns_180_exactly()
    {
        ConnectorFrame previous = new(Vec3.Zero, -Vec3.UnitZ, Vec3.UnitX); // chain runs down
        ConnectorFrame inFacingDown = new(new Vec3(1, 2, 3), -Vec3.UnitZ, Vec3.UnitY); // must face up
        ConnectorFrame placed = Mating.Apply(Mating.Solve(previous, inFacingDown, new RollReference(Vec3.UnitX, Vec3.UnitY), Angle.Zero), inFacingDown);
        Near(Vec3.UnitZ, placed.Z);
        Near(Vec3.UnitX, placed.X);
        Near(Vec3.Zero, placed.Origin);
    }

    [Fact]
    public void Connection_along_the_pipe_uses_the_fallback_reference()
    {
        Vec3 x = Mating.RollZeroX(East.Axis, RollReference.For(East, Deg(90)));
        Near(East.Radial(Deg(90)), x);
    }

    [Fact]
    public void Angled_part_turns_the_rest_of_the_chain()
    {
        // An air vent: inlet at the bottom facing down, outlet 80 mm up at 90° (facing +X in the family).
        ConnectorFrame ventIn = new(Vec3.Zero, -Vec3.UnitZ, Vec3.UnitX);
        ConnectorFrame ventOut = new(new Vec3(0, 0, 80), Vec3.UnitX, Vec3.UnitY);

        ConnectorFrame takeoff = TakeoffOut(East, Deg(90), new Vec3(0, -30, 0)); // chain points right (−Y)
        var steps = Mating.Solve(takeoff, ventIn, RollReference.For(East, Deg(90)), Angle.Zero);
        ConnectorFrame outAfter = Mating.Apply(steps, ventOut);

        Near(80, (outAfter.Origin - takeoff.Origin).Length); // rigid: the outlet stays 80 mm from the inlet
        Near(0, outAfter.Z.Dot(takeoff.Z)); // the outlet turns 90° off the chain axis
        Near(East.Axis, outAfter.Z); // with Roll 0 the vent's +X (its outlet) points downstream

        // The next part mates to the turned outlet.
        ConnectorFrame next = Mating.Apply(Mating.Solve(outAfter, DroppedIn, RollReference.For(East, Deg(90)), Angle.Zero), DroppedIn);
        Near(-outAfter.Z, next.Z);
        Near(outAfter.Origin, next.Origin);
    }
}

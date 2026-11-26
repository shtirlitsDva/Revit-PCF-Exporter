using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Geometry;

/// <summary>
/// Which jig changes may move the captured preview rigidly (spec, implementation-choices: jig preview capture). The chain
/// is built the way the Revit edge builds it (takeoff, then each part mated with <see cref="Mating"/>), with an angled
/// part first, the case decision 10 asks for.
/// </summary>
public sealed class MemberFrameTests
{
    private static readonly PipeFrame Sloped = Pipe(new Vec3(1, 0.4, 0.2), outerRadiusMm: 30);
    private static readonly Instrument Tt45 = Instrument("tt45", inclinationDeg: 45);

    // Family coordinates. Part 1 is an elbow whose outlet is at 90° to its inlet (like the air vent); part 2 a head.
    private static readonly ConnectorFrame ElbowIn = new(Vec3.Zero, new Vec3(0, 0, -1), Vec3.UnitX);
    private static readonly ConnectorFrame ElbowOut = new(new Vec3(40, 0, 40), Vec3.UnitX, Vec3.UnitY);
    private static readonly ConnectorFrame HeadIn = new(Vec3.Zero, new Vec3(0, 0, -1), Vec3.UnitX);
    private static readonly Vec3 HeadMarker = new(10, 25, 60); // a point on the head, off every axis

    /// <summary>Where the head's marker lands when the chain is really built for this member.</summary>
    private static Vec3 Build(MemberPlacement member)
    {
        RollReference reference = RollReference.For(Sloped, member.Angle);
        var takeoffOut = new ConnectorFrame(member.WallPoint, member.Direction, Mating.RollZeroX(member.Direction, reference));
        IReadOnlyList<RigidStep> elbow = Mating.Solve(takeoffOut, ElbowIn, reference, Angle.Zero);
        IReadOnlyList<RigidStep> head = Mating.Solve(Mating.Apply(elbow, ElbowOut), HeadIn, reference, Deg(30));
        return Mating.Apply(head, HeadMarker);
    }

    private static Vec3 Moved(MemberPlacement captured, MemberPlacement now) =>
        MemberFrame.Move(Build(captured), MemberFrame.Of(captured, Sloped), MemberFrame.Of(now, Sloped));

    private static readonly JigPose Start = new(Deg(20), AlongPipe.Downstream, AlongPipe.Downstream);

    [Fact]
    public void A_turn_around_the_pipe_is_a_rigid_move_of_the_capture()
    {
        PlacementPlan plan = PlacementPlans.For(Tt45);
        MemberPlacement captured = Layouts.Lay(plan, Sloped, Start).Single();
        MemberPlacement turned = Layouts.Lay(plan, Sloped, Start with { Angle = Deg(145) }).Single();
        Near(Build(turned), Moved(captured, turned), 1e-6);
    }

    [Fact]
    public void A_row_flip_is_a_rigid_move_of_each_captured_member()
    {
        var plan = new RowPlan([new RowSlot(Tt45, 0, Angle.Zero), new RowSlot(Tt45, 150, Deg(180))]);
        IReadOnlyList<MemberPlacement> captured = Layouts.Lay(plan, Sloped, Start);
        IReadOnlyList<MemberPlacement> flipped = Layouts.Lay(plan, Sloped, Start with { RowDirection = AlongPipe.Upstream });
        for (int i = 0; i < captured.Count; i++)
            Near(Build(flipped[i]), Moved(captured[i], flipped[i]), 1e-6);
    }

    [Fact]
    public void A_lean_flip_is_not_rigid_so_the_preview_captures_both_leans()
    {
        PlacementPlan plan = PlacementPlans.For(Tt45);
        MemberPlacement captured = Layouts.Lay(plan, Sloped, Start).Single();
        MemberPlacement flipped = Layouts.Lay(plan, Sloped, Start with { Lean = AlongPipe.Upstream }).Single();
        Assert.True((Build(flipped) - Moved(captured, flipped)).Length > 1,
            "moving the downstream capture would draw the head somewhere the real chain does not go");
    }
}

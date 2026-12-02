using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Geometry;

public sealed class LayoutTests
{
    private const double R = 30;
    private static readonly Vec3 Pick = new(1000, 2000, 3000);
    private static readonly PipeFrame Sloped = Pipe(new Vec3(1, 0.55, 0.35), R, Pick);

    private static double Along(PipeFrame pipe, Vec3 point) => (point - pipe.Origin).Dot(pipe.Axis);

    [Fact]
    public void Single_radial_instrument_starts_at_the_pick()
    {
        MemberPlacement m = Layouts.Lay(PlacementPlans.For(Instrument("pt")), Sloped, JigPose.Default with { Angle = Deg(90) }).Single();
        Near(Pick, m.AxisOrigin);
        Near(Sloped.Radial(Deg(90)), m.Direction);
        Near(Pick + Sloped.Radial(Deg(90)) * R, m.WallPoint);
    }

    [Theory]
    [InlineData(AlongPipe.Downstream)]
    [InlineData(AlongPipe.Upstream)]
    public void Single_45_instrument_has_its_takeoff_at_the_pick_section(AlongPipe lean)
    {
        MemberPlacement m = Layouts.Lay(PlacementPlans.For(Instrument("tt45", 45)), Sloped, JigPose.Default with { Lean = lean }).Single();
        Near(0, Along(Sloped, m.WallPoint));
        Near(-R * lean.Sign(), Along(Sloped, m.AxisOrigin)); // R·cot 45° = R before the takeoff
        Near(R, (m.WallPoint - Pick).RejectFrom(Sloped.Axis).Length); // on the outside wall
    }

    [Theory]
    [InlineData(AlongPipe.Downstream)]
    [InlineData(AlongPipe.Upstream)]
    public void Hedgehog_axes_all_meet_at_C_and_takeoffs_sit_at_R_over_sin_alpha(AlongPipe lean)
    {
        Instrument tt45 = Instrument("tt45", 45);
        var plan = new HedgehogPlan([.. HedgehogLayout.DefaultAngles.Select(a => new HedgehogSlot(tt45, a))]);
        IReadOnlyList<MemberPlacement> members = Layouts.Lay(plan, Sloped, JigPose.Default with { Angle = Deg(30), Lean = lean });

        Assert.Equal(4, members.Count);
        double[] expectedAngles = [30, 100, 210, 280];
        for (int i = 0; i < 4; i++)
        {
            Near(Pick, members[i].AxisOrigin);
            Near(R / Math.Sin(Math.PI / 4), (members[i].WallPoint - Pick).Length);
            Near(R, (members[i].WallPoint - Pick).RejectFrom(Sloped.Axis).Length);
            Assert.Equal(expectedAngles[i], Sloped.AngleOf(members[i].Direction).Value.Degrees, 9);
        }
        // All four takeoffs sit on one cross-section, on the lean side of C: they line up by construction.
        Assert.All(members, m => Near(R * lean.Sign(), Along(Sloped, m.WallPoint)));
        Assert.All(members, m => Assert.Equal(lean, m.Lean));
    }

    [Theory]
    [InlineData(AlongPipe.Downstream)]
    [InlineData(AlongPipe.Upstream)]
    public void Row_spacing_is_centre_to_centre_of_the_takeoffs_even_with_mixed_inclinations(AlongPipe direction)
    {
        var plan = new RowPlan(
        [
            new RowSlot(Instrument("tt"), 0, Angle.Zero),
            new RowSlot(Instrument("tt45", 45), 150, Deg(180)),
            new RowSlot(Instrument("pt"), 300, Angle.Zero),
        ]);
        IReadOnlyList<MemberPlacement> m = Layouts.Lay(plan, Sloped, new JigPose(Deg(10), AlongPipe.Downstream, direction));

        double s = direction.Sign();
        Near(0, Along(Sloped, m[0].WallPoint));
        Near(150 * s, Along(Sloped, m[1].WallPoint));
        Near(300 * s, Along(Sloped, m[2].WallPoint));
        Assert.Equal(190, Sloped.AngleOf(m[1].Direction).Value.Degrees, 9); // group angle + member offset
    }

    [Fact]
    public void Row_offsets_accumulate_the_spacings()
    {
        Profile profile = Norsyn.Instruments.Seeds.StarterProfiles.All()[0];
        InstrumentGroup row = profile.Groups.Single(g => g.Id.Value == "row");
        IReadOnlyList<double> offsets = PlacementPlans.For(row, profile) switch
        {
            RowPlan r => [.. r.Slots.Select(s => s.OffsetMm)],
            SinglePlan or HedgehogPlan => [],
        };
        Assert.Equal([0.0, 150.0, 300.0], offsets);
    }
}

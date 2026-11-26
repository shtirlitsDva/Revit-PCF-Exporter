using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Geometry;

public sealed class PipeFitTests
{
    private const double R = 57;
    private static readonly PipeFrame Horizontal = Pipe(new Vec3(1, 0, 0), R);

    private static RowPlan TtPtTi() => new(
    [
        new RowSlot(Instrument("tt"), 0, Angle.Zero),
        new RowSlot(Instrument("pt"), 150, Angle.Zero),
        new RowSlot(Instrument("ti"), 300, Angle.Zero),
    ]);

    [Fact]
    public void A_row_that_runs_past_the_pipe_end_does_not_fit_and_says_by_how_much()
    {
        // Live, 2026-11-26: picked 100 mm before the end, Revit put PT 50 mm and TI 200 mm past it instead of refusing.
        IReadOnlyList<MemberPlacement> members = Layouts.Lay(TtPtTi(), Horizontal, JigPose.Default);
        UnitResult<InstrumentsError> fit = PipeFit.Check(members, Horizontal, Span(2490, 100));
        Assert.True(fit.IsFailure);
        Assert.Equal("fit.pipeend", fit.Error.Code);
        Assert.Equal("PT would reach 58 mm past the downstream end of this pipe.", fit.Error.Message);
    }

    [Fact]
    public void The_same_row_fits_the_other_way()
    {
        IReadOnlyList<MemberPlacement> members =
            Layouts.Lay(TtPtTi(), Horizontal, JigPose.Default with { RowDirection = AlongPipe.Upstream });
        Assert.True(PipeFit.Check(members, Horizontal, Span(2490, 100)).IsSuccess);
    }

    [Fact]
    public void A_takeoff_needs_half_its_size_of_pipe_beyond_its_centre()
    {
        IReadOnlyList<MemberPlacement> members = Layouts.Lay(PlacementPlans.For(Instrument("pt")), Horizontal, JigPose.Default);
        Assert.True(PipeFit.Check(members, Horizontal, Span(1000, 5)).IsFailure); // DN15: 7.5 mm each side
        Assert.True(PipeFit.Check(members, Horizontal, Span(1000, 7.5)).IsSuccess);
    }

    [Fact]
    public void An_inclined_chain_needs_its_centre_line_crossing_on_the_pipe()
    {
        // TT 45° leaning downstream: the axis crosses the centre line R · cot 45° = R before the takeoff.
        IReadOnlyList<MemberPlacement> members =
            Layouts.Lay(PlacementPlans.For(Instrument("tt45", 45)), Horizontal, JigPose.Default);
        UnitResult<InstrumentsError> fit = PipeFit.Check(members, Horizontal, Span(R - 10, 1000));
        Assert.True(fit.IsFailure);
        Assert.Contains("10 mm past the upstream end", fit.Error.Message);
        Assert.True(PipeFit.Check(members, Horizontal, Span(R, 1000)).IsSuccess);
    }

    [Fact]
    public void An_inclined_takeoff_covers_half_its_size_over_sin_alpha_along_the_pipe()
    {
        // DN15 at 45°: 7.5 / sin 45° ≈ 10.6 mm each side of the takeoff's centre, not 7.5 mm.
        IReadOnlyList<MemberPlacement> members =
            Layouts.Lay(PlacementPlans.For(Instrument("tt45", 45)), Horizontal, JigPose.Default);
        Assert.True(PipeFit.Check(members, Horizontal, Span(1000, 10)).IsFailure);
        Assert.True(PipeFit.Check(members, Horizontal, Span(1000, 10.7)).IsSuccess);
    }

    [Fact]
    public void The_same_pipe_give_or_take_rounding_is_unchanged()
    {
        PipeFrame picked = Pipe(new Vec3(1, 0, 0), 57);
        Assert.True(PipeFit.Unchanged(picked, Pipe(new Vec3(1, 1e-6, 0), 57.01, new Vec3(0.1, 0.2, 0))).IsSuccess);
    }

    [Theory]
    [InlineData("moved 1 mm sideways", 1, 0, 57, 1)]
    [InlineData("turned 1°", 0.99984769515639127, 0.017452406437283512, 57, 0)]
    [InlineData("reversed", -1, 0, 57, 0)]
    [InlineData("resized to DN150", 1, 0, 84.15, 0)]
    public void A_pipe_changed_since_the_pick_must_be_picked_again(string change, double axisX, double axisY, double outerRadiusMm, double originY)
    {
        // Review, 2026-11-26: the chains are built from the picked frame, so a resized pipe got them at the old wall.
        PipeFrame now = Pipe(new Vec3(axisX, axisY, 0), outerRadiusMm, new Vec3(0, originY, 0));
        UnitResult<InstrumentsError> unchanged = PipeFit.Unchanged(Pipe(new Vec3(1, 0, 0), 57), now);
        Assert.True(unchanged.IsFailure, change);
        Assert.Equal("pipe.changed", unchanged.Error.Code);
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(10, double.NaN)]
    [InlineData(double.PositiveInfinity, 10)]
    public void A_span_must_be_a_finite_distance_of_zero_or_more_each_way(double upstreamMm, double downstreamMm)
    {
        Assert.Equal("pipe.span", Fails(PipeSpan.Create(upstreamMm, downstreamMm)).Code);
    }
}

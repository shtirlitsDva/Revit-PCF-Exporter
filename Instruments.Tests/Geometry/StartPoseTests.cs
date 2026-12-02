using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;
using Norsyn.Instruments.Geometry;
using static Norsyn.Instruments.Tests.TestHelpers;

namespace Norsyn.Instruments.Tests.Geometry;

/// <summary>Owner decision 7: the remembered angle number, corrected for pipes drawn the other way.</summary>
public sealed class StartPoseTests
{
    private static readonly PipeFrame East = Pipe(Vec3.UnitX);
    private static readonly PipeFrame West = Pipe(-Vec3.UnitX);
    private static readonly PipeFrame North = Pipe(Vec3.UnitY);

    [Fact]
    public void First_placement_starts_up_downstream() =>
        Assert.Equal(JigPose.Default, StartPose.For(East, Maybe<LastPlacement>.None));

    [Fact]
    public void Same_direction_keeps_the_number()
    {
        LastPlacement last = LastPlacement.Of(East, new JigPose(Deg(60), AlongPipe.Upstream, AlongPipe.Downstream));
        JigPose next = StartPose.For(East, last);
        Assert.Equal(Deg(60), next.Angle);
        Assert.Equal(AlongPipe.Upstream, next.Lean);
    }

    [Theory]
    [InlineData(60, 300)]
    [InlineData(90, 270)]
    [InlineData(45, 315)]
    [InlineData(0, 0)]
    [InlineData(180, 180)]
    public void Reversed_pipe_mirrors_the_number_and_keeps_the_world_direction(double remembered, double expected)
    {
        LastPlacement last = LastPlacement.Of(East, new JigPose(Deg(remembered), AlongPipe.Downstream, AlongPipe.Downstream));
        JigPose next = StartPose.For(West, last);
        Assert.Equal(expected, next.Angle.Degrees, 9);
        Near(last.WorldRadial, West.Radial(next.Angle));
    }

    [Fact]
    public void Reversed_pipe_flips_lean_and_row_direction_so_they_keep_their_world_direction()
    {
        LastPlacement last = LastPlacement.Of(East, new JigPose(Deg(0), AlongPipe.Downstream, AlongPipe.Upstream));
        JigPose next = StartPose.For(West, last);
        Assert.Equal(AlongPipe.Upstream, next.Lean);
        Assert.Equal(AlongPipe.Downstream, next.RowDirection);
        Near(last.WorldLeanAxis, West.Axis * next.Lean.Sign());
    }

    [Fact]
    public void Perpendicular_pipe_keeps_the_lean()
    {
        LastPlacement last = LastPlacement.Of(East, new JigPose(Deg(90), AlongPipe.Upstream, AlongPipe.Downstream));
        Assert.Equal(AlongPipe.Upstream, StartPose.For(North, last).Lean);
    }

    [Fact]
    public void Candidates_are_the_number_and_its_mirror() =>
        Assert.Equal([Deg(60), Deg(300)], StartPose.Candidates(Deg(60)));
}

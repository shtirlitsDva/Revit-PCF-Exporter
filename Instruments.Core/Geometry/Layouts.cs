using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Geometry;

/// <summary>What the user is placing, with every group member resolved to its instrument.</summary>
public union PlacementPlan(SinglePlan, RowPlan, HedgehogPlan);

public sealed record SinglePlan(Instrument Instrument);

/// <summary>A row: slot 0 at the pick, every slot <see cref="RowSlot.OffsetMm"/> from it along the row direction.</summary>
public sealed record RowPlan(IReadOnlyList<RowSlot> Slots);

/// <summary>A row member: offset from the pick to its takeoff (sum of the spacings before it), and its angle offset.</summary>
public sealed record RowSlot(Instrument Instrument, double OffsetMm, Angle AngleOffset);

/// <summary>A hedgehog: every member's axis runs from the pick (C) at its own angle.</summary>
public sealed record HedgehogPlan(IReadOnlyList<HedgehogSlot> Slots);

public sealed record HedgehogSlot(Instrument Instrument, Angle Angle);

/// <summary>
/// Where one chain goes. <see cref="AxisOrigin"/> is where its axis crosses the pipe centre line (the dummy pipe starts
/// there), <see cref="Direction"/> the unit chain axis and <see cref="WallPoint"/> where the axis meets the outside of the
/// pipe (the takeoff).
/// </summary>
public sealed record MemberPlacement(Instrument Instrument, Angle Angle, AlongPipe Lean, Vec3 AxisOrigin, Vec3 Direction, Vec3 WallPoint);

public static class PlacementPlans
{
    public static PlacementPlan For(Instrument instrument) => new SinglePlan(instrument);

    public static PlacementPlan For(InstrumentGroup group, Profile profile) => group.Layout switch
    {
        RowLayout row => new RowPlan(RowSlots(row, profile)),
        HedgehogLayout hedgehog => new HedgehogPlan(
            [.. hedgehog.Members.Select(m => new HedgehogSlot(profile.InstrumentOf(m.Instrument), m.Angle))]),
    };

    private static IReadOnlyList<RowSlot> RowSlots(RowLayout row, Profile profile)
    {
        var slots = new List<RowSlot> { new(profile.InstrumentOf(row.Lead.Instrument), 0, row.Lead.AngleOffset) };
        double offset = 0;
        foreach (RowFollower follower in row.Followers)
        {
            offset += follower.Spacing.Value;
            slots.Add(new RowSlot(profile.InstrumentOf(follower.Instrument), offset, follower.AngleOffset));
        }
        return slots;
    }

    /// <summary>The instruments a plan builds, in order.</summary>
    public static IReadOnlyList<Instrument> Instruments(PlacementPlan plan) => plan switch
    {
        SinglePlan single => [single.Instrument],
        RowPlan row => [.. row.Slots.Select(s => s.Instrument)],
        HedgehogPlan hedgehog => [.. hedgehog.Slots.Select(s => s.Instrument)],
    };
}

/// <summary>
/// Takeoff geometry for an inclined chain. The ONE place that decides how far a chain's centre-line crossing lies from
/// its takeoff on the wall; correct it here if Revit's olet lands elsewhere at 45° (spike question).
/// </summary>
public static class TakeoffGeometry
{
    /// <summary>Distance along the chain axis from the centre line to the outside wall: R / sin α.</summary>
    public static double WallDistanceMm(double outerRadiusMm, Inclination inclination) =>
        outerRadiusMm / Math.Sin(inclination.Radians);

    /// <summary>Along-pipe distance from the centre-line crossing to the takeoff: R · cot α (0 at 90°).</summary>
    public static double AnchorOffsetMm(double outerRadiusMm, Inclination inclination) =>
        inclination.IsNormal ? 0 : outerRadiusMm * Math.Cos(inclination.Radians) / Math.Sin(inclination.Radians);
}

/// <summary>
/// Lays a plan out on the pipe for a jig pose (spec, placement → Groups).
/// Single: the takeoff sits at the pick's cross-section; an inclined axis crosses the centre line R·cot α before it.
/// Row: takeoffs at the pick and then centre to centre at the spacings (decision 8), each member turned by its offset.
/// Hedgehog: every axis runs from C = the pick, so the takeoffs line up by construction at R / sin α from C.
/// </summary>
public static class Layouts
{
    public static IReadOnlyList<MemberPlacement> Lay(PlacementPlan plan, PipeFrame pipe, JigPose pose) => plan switch
    {
        SinglePlan single => [AtTakeoff(single.Instrument, pipe, pipe.Origin, pose.Angle, pose.Lean)],
        RowPlan row => [.. row.Slots.Select(slot => AtTakeoff(
            slot.Instrument,
            pipe,
            pipe.Origin + pipe.Axis * (slot.OffsetMm * pose.RowDirection.Sign()),
            pose.Angle + slot.AngleOffset,
            pose.Lean))],
        HedgehogPlan hedgehog => [.. hedgehog.Slots.Select(slot => FromAxisOrigin(
            slot.Instrument, pipe, pipe.Origin, pose.Angle + slot.Angle, pose.Lean))],
    };

    /// <summary>A chain whose takeoff sits at the cross-section through <paramref name="takeoffSection"/>.</summary>
    private static MemberPlacement AtTakeoff(Instrument instrument, PipeFrame pipe, Vec3 takeoffSection, Angle angle, AlongPipe lean)
    {
        double back = TakeoffGeometry.AnchorOffsetMm(pipe.OuterRadiusMm, instrument.Inclination) * lean.Sign();
        return FromAxisOrigin(instrument, pipe, takeoffSection - pipe.Axis * back, angle, lean);
    }

    private static MemberPlacement FromAxisOrigin(Instrument instrument, PipeFrame pipe, Vec3 axisOrigin, Angle angle, AlongPipe lean)
    {
        Vec3 direction = pipe.Branch(angle, instrument.Inclination, lean);
        Vec3 wall = axisOrigin + direction * TakeoffGeometry.WallDistanceMm(pipe.OuterRadiusMm, instrument.Inclination);
        return new MemberPlacement(instrument, angle, lean, axisOrigin, direction, wall);
    }
}

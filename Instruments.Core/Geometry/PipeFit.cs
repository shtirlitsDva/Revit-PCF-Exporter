using System;
using System.Collections.Generic;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Geometry;

/// <summary>How far the picked pipe reaches from the pick along its centre line, upstream and downstream (mm).</summary>
public sealed record PipeSpan(double UpstreamMm, double DownstreamMm);

/// <summary>
/// Whether a layout's takeoffs land on the picked pipe (spec, implementation-choices: jig preview capture). Revit's
/// NewTakeoffFitting does not refuse a takeoff past the pipe end: it places it in the air, still "connected" (live,
/// 2026-11-26), so the add-in checks this itself, before the capture, on every flip and before placing.
/// </summary>
public static class PipeFit
{
    /// <summary>Rounding slack, so a takeoff that ends exactly at the pipe end still fits.</summary>
    private const double ToleranceMm = 0.5;

    /// <summary>
    /// Every takeoff (its centre on the wall plus half its size) and every centre-line crossing of an inclined chain lie
    /// within the pipe.
    /// </summary>
    public static UnitResult<InstrumentsError> Check(IReadOnlyList<MemberPlacement> members, PipeFrame pipe, PipeSpan span)
    {
        foreach (MemberPlacement member in members)
        {
            double halfWidth = member.Instrument.Takeoff.Size.Value / 2;
            foreach ((Vec3 point, double reach) in new[] { (member.WallPoint, halfWidth), (member.AxisOrigin, 0.0) })
            {
                double along = (point - pipe.Origin).Dot(pipe.Axis);
                double pastDownstream = along + reach - span.DownstreamMm;
                double pastUpstream = -along + reach - span.UpstreamMm;
                if (pastDownstream > ToleranceMm)
                    return PastEnd(member, pastDownstream, "downstream");
                if (pastUpstream > ToleranceMm)
                    return PastEnd(member, pastUpstream, "upstream");
            }
        }
        return UnitResult.Success<InstrumentsError>();
    }

    private static InstrumentsError PastEnd(MemberPlacement member, double mm, string end) =>
        InstrumentsError.Validation("fit.pipeend",
            $"{member.Instrument.Tag.Value} would reach {Math.Ceiling(Math.Round(mm, 3)):0} mm past the {end} end of this pipe.");
}

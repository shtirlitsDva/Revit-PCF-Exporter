using System;
using System.Collections.Generic;
using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Geometry;

/// <summary>How far the picked pipe reaches from the pick along its centre line, upstream and downstream (mm).</summary>
public sealed record PipeSpan
{
    private PipeSpan(double upstreamMm, double downstreamMm)
    {
        UpstreamMm = upstreamMm;
        DownstreamMm = downstreamMm;
    }

    public double UpstreamMm { get; }

    public double DownstreamMm { get; }

    public static Result<PipeSpan, InstrumentsError> Create(double upstreamMm, double downstreamMm) =>
        double.IsFinite(upstreamMm) && double.IsFinite(downstreamMm) && upstreamMm >= 0 && downstreamMm >= 0
            ? new PipeSpan(upstreamMm, downstreamMm)
            : InstrumentsError.Validation("pipe.span",
                $"The pipe must reach 0 mm or more each way from the pick, not {upstreamMm:0.#} mm and {downstreamMm:0.#} mm.");
}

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
    /// Every takeoff (its centre on the wall plus half its size, stretched by 1 / sin α where the chain is inclined) and
    /// every centre-line crossing of an inclined chain lie within the pipe.
    /// </summary>
    public static UnitResult<InstrumentsError> Check(IReadOnlyList<MemberPlacement> members, PipeFrame pipe, PipeSpan span)
    {
        foreach (MemberPlacement member in members)
        {
            double footprint = member.Instrument.Takeoff.Size.Value / 2 / Math.Sin(member.Instrument.Inclination.Radians);
            foreach ((Vec3 point, double reach) in new[] { (member.WallPoint, footprint), (member.AxisOrigin, 0.0) })
            {
                double along = (point - pipe.Origin).Dot(pipe.Axis);
                double pastDownstream = along + reach - span.DownstreamMm;
                double pastUpstream = -along + reach - span.UpstreamMm;
                if (pastDownstream > ToleranceMm)
                    return PastEnd(member, pastDownstream, AlongPipe.Downstream);
                if (pastUpstream > ToleranceMm)
                    return PastEnd(member, pastUpstream, AlongPipe.Upstream);
            }
        }
        return UnitResult.Success<InstrumentsError>();
    }

    private static InstrumentsError PastEnd(MemberPlacement member, double mm, AlongPipe end) =>
        InstrumentsError.Validation("fit.pipeend",
            $"{member.Instrument.Tag.Value} would reach {Math.Ceiling(Math.Round(mm, 3)):0} mm past the {Name(end)} end of this pipe.");

    private static string Name(AlongPipe end) => end switch
    {
        AlongPipe.Downstream => "downstream",
        AlongPipe.Upstream => "upstream",
        _ => throw new ArgumentOutOfRangeException(nameof(end), end, null),
    };
}

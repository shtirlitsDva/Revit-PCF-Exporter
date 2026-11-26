using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Geometry;

/// <summary>
/// The jig's adjustable state for one placement: the angle around the pipe, the lean of angled chains (decision 6) and
/// the direction a row runs along the pipe.
/// </summary>
public sealed record JigPose(Angle Angle, AlongPipe Lean, AlongPipe RowDirection)
{
    public static JigPose Default { get; } = new(Angle.Zero, AlongPipe.Downstream, AlongPipe.Downstream);
}

/// <summary>What one placement leaves for the next: its pose, and the world directions of its angle and lean.</summary>
public sealed record LastPlacement(JigPose Pose, Vec3 WorldRadial, Vec3 WorldLeanAxis, Vec3 WorldRowAxis)
{
    public static LastPlacement Of(PipeFrame pipe, JigPose pose) =>
        new(pose, pipe.Radial(pose.Angle), pipe.Axis * pose.Lean.Sign(), pipe.Axis * pose.RowDirection.Sign());
}

/// <summary>
/// Where the next placement starts (owner decision 7, with the v2 default for the maths).
/// The angle NUMBER is remembered. A pipe drawn the other way mirrors its cross-section (up stays up, left and right
/// swap), so the candidate that keeps pointing the general way of the last instrument is θ or 360° − θ; 0° and 180°
/// never change. The lean and the row direction flip when the new pipe runs against the last one, so both keep their world direction.
/// </summary>
public static class StartPose
{
    /// <summary>The angles the remembered number may turn into. The ONE place to change if the owner picks another rule.</summary>
    public static IReadOnlyList<Angle> Candidates(Angle remembered) => [remembered, remembered.Mirrored];

    public static JigPose For(PipeFrame pipe, Maybe<LastPlacement> last) =>
        last.Match(
            l => new JigPose(ResolveAngle(pipe, l), KeepWorldSense(pipe, l.Pose.Lean, l.WorldLeanAxis), KeepWorldSense(pipe, l.Pose.RowDirection, l.WorldRowAxis)),
            () => JigPose.Default);

    public static Angle ResolveAngle(PipeFrame pipe, LastPlacement last)
    {
        IReadOnlyList<Angle> candidates = Candidates(last.Pose.Angle);
        Angle best = candidates[0];
        double bestDot = pipe.Radial(best).Dot(last.WorldRadial);
        foreach (Angle candidate in candidates.Skip(1))
        {
            double dot = pipe.Radial(candidate).Dot(last.WorldRadial);
            if (dot > bestDot + 1e-9)
            {
                best = candidate;
                bestDot = dot;
            }
        }
        return best;
    }

    /// <summary>The same lean or row direction, flipped if on this pipe it would point against its last world direction.</summary>
    public static AlongPipe KeepWorldSense(PipeFrame pipe, AlongPipe last, Vec3 lastWorldAxis) =>
        (pipe.Axis * last.Sign()).Dot(lastWorldAxis) < 0 ? last.Flipped() : last;
}

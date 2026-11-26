using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Geometry;

/// <summary>A connector's coordinate system: origin, Z out of the connector (its flow face normal) and X across it.</summary>
public readonly record struct ConnectorFrame(Vec3 Origin, Vec3 Z, Vec3 X);

/// <summary>One rigid move the Revit edge applies to a placed part, in order (ElementTransformUtils Rotate / Move).</summary>
public union RigidStep(RotationStep, TranslationStep);

/// <summary>Right-hand rotation by <see cref="AngleRadians"/> about the line through <see cref="Point"/> along the unit <see cref="Axis"/>.</summary>
public sealed record RotationStep(Vec3 Point, Vec3 Axis, double AngleRadians);

public sealed record TranslationStep(Vec3 Delta);

/// <summary>
/// The direction a part's In-connector X axis points at Roll 0, projected across the connection axis. <see cref="Primary"/>
/// is the host pipe's downstream axis; <see cref="Fallback"/> (the chain's radial) is used when the connection runs
/// along the pipe. This makes Roll 0 the same head orientation relative to the pipe at every angle and on every pipe.
/// </summary>
public sealed record RollReference(Vec3 Primary, Vec3 Fallback)
{
    public static RollReference For(PipeFrame pipe, Angle angle) => new(pipe.Axis, pipe.Radial(angle));
}

/// <summary>
/// Mates a placed part to the free end of the chain (spec, placement → chain building; decision 10). Uses the connector
/// coordinate systems only, never the line between a part's connectors, so angled parts (an air vent with its outlet at
/// 90° to its inlet) turn the rest of the chain correctly.
/// Result: the part's In connector sits on the previous Out connector, its Z points the opposite way, and its X points
/// along the <see cref="RollReference"/> turned by the part's Roll (right-handed about the outgoing direction, i.e.
/// clockwise looking along the chain).
/// Two rotations about the In connector's origin, then one move — no matrix decomposition, so the 180° turn (the usual
/// case when a part is dropped in its family orientation) is exact.
/// </summary>
public static class Mating
{
    private const double ParallelTolerance = 1e-9;

    public static IReadOnlyList<RigidStep> Solve(ConnectorFrame previousOut, ConnectorFrame partIn, RollReference reference, Angle roll)
    {
        Vec3 outgoing = previousOut.Z.Unit();
        Vec3 targetZ = -outgoing;
        Vec3 targetX = RollZeroX(outgoing, reference).RotateAbout(outgoing, roll.Radians);

        var steps = new List<RigidStep>(3);
        Vec3 z = partIn.Z.Unit();
        Vec3 x = partIn.X.Unit();

        // 1. Z onto the target Z.
        Vec3 cross = z.Cross(targetZ);
        double angle1 = Math.Atan2(cross.Length, z.Dot(targetZ));
        if (angle1 > ParallelTolerance)
        {
            Vec3 axis1 = cross.Length > ParallelTolerance ? cross.Unit() : x; // anti-parallel: X is perpendicular to Z
            steps.Add(new RotationStep(partIn.Origin, axis1, angle1));
            x = x.RotateAbout(axis1, angle1);
        }

        // 2. About the connection axis, X onto the target X.
        double angle2 = x.SignedAngleTo(targetX, targetZ);
        if (Math.Abs(angle2) > ParallelTolerance)
            steps.Add(new RotationStep(partIn.Origin, targetZ, angle2));

        // 3. Onto the previous Out connector.
        Vec3 delta = previousOut.Origin - partIn.Origin;
        if (delta.Length > ParallelTolerance)
            steps.Add(new TranslationStep(delta));

        return steps;
    }

    /// <summary>The X a part's In connector has at Roll 0: the reference projected across the connection axis.</summary>
    public static Vec3 RollZeroX(Vec3 outgoing, RollReference reference) =>
        reference.Primary.RejectFrom(outgoing).TryNormalize(1e-6)
            .Or(() => reference.Fallback.RejectFrom(outgoing).TryNormalize(1e-6))
            .Match(v => v, () => AnyPerpendicular(outgoing));

    public static Vec3 Apply(IEnumerable<RigidStep> steps, Vec3 point) =>
        steps.Aggregate(point, (p, step) => step switch
        {
            RotationStep r => r.Point + (p - r.Point).RotateAbout(r.Axis, r.AngleRadians),
            TranslationStep t => p + t.Delta,
        });

    public static Vec3 ApplyToVector(IEnumerable<RigidStep> steps, Vec3 vector) =>
        steps.Aggregate(vector, (v, step) => step switch
        {
            RotationStep r => v.RotateAbout(r.Axis, r.AngleRadians),
            TranslationStep => v,
        });

    public static ConnectorFrame Apply(IReadOnlyList<RigidStep> steps, ConnectorFrame frame) =>
        new(Apply(steps, frame.Origin), ApplyToVector(steps, frame.Z), ApplyToVector(steps, frame.X));

    private static Vec3 AnyPerpendicular(Vec3 unit) =>
        (Math.Abs(unit.Z) < 0.9 ? Vec3.UnitZ : Vec3.UnitX).RejectFrom(unit).Unit();
}

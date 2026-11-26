namespace Norsyn.Instruments.Geometry;

/// <summary>
/// A chain's own coordinate frame: origin at its takeoff on the pipe wall, Z along the chain axis, X the Roll-0 direction
/// (<see cref="Mating.RollZeroX"/>). A turn around the pipe and a row-direction flip map the built chain rigidly from one
/// frame onto the other, so the jig preview captures each member once per pick and then only moves it, with no Revit
/// transaction while the pick waits. A lean flip does NOT: every part's Roll-0 reference follows the pipe axis, which
/// the flip does not mirror, so parts after an angled part (and the olet saddle) end up elsewhere. The edge therefore
/// captures an inclined plan for both leans (spec, implementation-choices: jig preview capture; MemberFrameTests).
/// </summary>
public readonly record struct MemberFrame(Vec3 Origin, Vec3 X, Vec3 Y, Vec3 Z)
{
    public static MemberFrame Of(MemberPlacement member, PipeFrame pipe)
    {
        Vec3 z = member.Direction;
        Vec3 x = Mating.RollZeroX(z, RollReference.For(pipe, member.Angle));
        return new MemberFrame(member.WallPoint, x, z.Cross(x), z);
    }

    /// <summary>A point given in <paramref name="from"/> moved rigidly so that <paramref name="from"/> lands on <paramref name="to"/>.</summary>
    public static Vec3 Move(Vec3 point, MemberFrame from, MemberFrame to)
    {
        Vec3 local = point - from.Origin;
        double x = local.Dot(from.X), y = local.Dot(from.Y), z = local.Dot(from.Z);
        return to.Origin + to.X * x + to.Y * y + to.Z * z;
    }
}

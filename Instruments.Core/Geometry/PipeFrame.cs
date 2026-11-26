using CSharpFunctionalExtensions;
using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Geometry;

/// <summary>
/// The pipe at the picked point: origin on the centre line, axis A along the pipe's draw direction (downstream),
/// Up U = world up with its along-pipe part removed (north +Y for a vertical pipe) and Right V = A × U, which is "right"
/// when you look downstream. Angle θ around the pipe gives the radial cos θ·U + sin θ·V: 0° up, 90° right.
/// </summary>
public sealed record PipeFrame
{
    /// <summary>A pipe whose axis is within this sine of vertical counts as vertical (≈ 0.006°).</summary>
    public const double VerticalTolerance = 1e-4;

    private PipeFrame(Vec3 origin, Vec3 axis, Vec3 up, Vec3 right, double outerRadiusMm)
    {
        Origin = origin;
        Axis = axis;
        Up = up;
        Right = right;
        OuterRadiusMm = outerRadiusMm;
    }

    /// <summary>The picked point projected onto the centre line, mm.</summary>
    public Vec3 Origin { get; }

    /// <summary>A: unit vector downstream.</summary>
    public Vec3 Axis { get; }

    /// <summary>U: the 0° direction.</summary>
    public Vec3 Up { get; }

    /// <summary>V = A × U: the 90° direction.</summary>
    public Vec3 Right { get; }

    /// <summary>Half the host pipe's outside diameter, mm. Where a takeoff meets the wall.</summary>
    public double OuterRadiusMm { get; }

    public static Result<PipeFrame, InstrumentsError> Create(Vec3 origin, Vec3 downstream, double outerRadiusMm)
    {
        if (!double.IsFinite(outerRadiusMm) || outerRadiusMm <= 0)
            return InstrumentsError.Validation("pipe.radius", $"The pipe's outside radius must be more than 0 mm, not {outerRadiusMm:0.###} mm.");
        return downstream.TryNormalize()
            .ToResult(InstrumentsError.Validation("pipe.direction", "The pipe has no length, so it has no direction."))
            .Map(axis =>
            {
                Vec3 up = Vec3.UnitZ.RejectFrom(axis);
                Vec3 u = up.Length < VerticalTolerance ? Vec3.UnitY.RejectFrom(axis).Unit() : up.Unit();
                return new PipeFrame(origin, axis, u, axis.Cross(u), outerRadiusMm);
            });
    }

    /// <summary>The same pipe with another origin on its centre line.</summary>
    public PipeFrame At(Vec3 origin) => new(origin, Axis, Up, Right, OuterRadiusMm);

    /// <summary>Unit radial at angle θ: cos θ·U + sin θ·V.</summary>
    public Vec3 Radial(Angle angle) => Up * Math.Cos(angle.Radians) + Right * Math.Sin(angle.Radians);

    /// <summary>
    /// Unit direction of a chain axis at angle θ, inclination α and lean: sin α·radial + cos α·lean·A.
    /// At 90° it is the radial itself.
    /// </summary>
    public Vec3 Branch(Angle angle, Inclination inclination, AlongPipe lean) =>
        inclination.IsNormal
            ? Radial(angle)
            : (Radial(angle) * Math.Sin(inclination.Radians) + Axis * (Math.Cos(inclination.Radians) * lean.Sign())).Unit();

    /// <summary>The angle around this pipe of a world direction (its along-pipe part ignored); None if it runs along the pipe.</summary>
    public Maybe<Angle> AngleOf(Vec3 direction)
    {
        double u = direction.Dot(Up), v = direction.Dot(Right);
        return Math.Sqrt(u * u + v * v) > 1e-9 ? Angle.FromRadians(Math.Atan2(v, u)) : Maybe<Angle>.None;
    }
}

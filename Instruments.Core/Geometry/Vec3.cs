using CSharpFunctionalExtensions;

namespace Norsyn.Instruments.Geometry;

/// <summary>
/// A 3D point or vector. Core geometry works in millimetres and world coordinates (X east, Y north, Z up); the
/// Revit edges convert from and to Revit's internal feet with <see cref="Units"/>.
/// </summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public static Vec3 Zero => default;
    public static Vec3 UnitX { get; } = new(1, 0, 0);
    public static Vec3 UnitY { get; } = new(0, 1, 0);
    public static Vec3 UnitZ { get; } = new(0, 0, 1);

    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator -(Vec3 a) => new(-a.X, -a.Y, -a.Z);
    public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public static Vec3 operator *(double s, Vec3 a) => a * s;

    public double Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;

    public Vec3 Cross(Vec3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);

    public double Length => Math.Sqrt(Dot(this));

    /// <summary>The unit vector, or None when this vector is (almost) zero.</summary>
    public Maybe<Vec3> TryNormalize(double tolerance = 1e-12)
    {
        double length = Length;
        return length > tolerance ? this * (1.0 / length) : Maybe<Vec3>.None;
    }

    /// <summary>The unit vector, where the caller guarantees a non-zero vector by construction.</summary>
    public Vec3 Unit() =>
        TryNormalize().Match(v => v, () => throw new InvalidOperationException("Cannot normalize a zero vector."));

    /// <summary>This vector without its component along the unit vector <paramref name="unitNormal"/>.</summary>
    public Vec3 RejectFrom(Vec3 unitNormal) => this - unitNormal * Dot(unitNormal);

    /// <summary>
    /// Right-hand rotation about the unit axis <paramref name="unitAxis"/> (Rodrigues). A positive angle turns
    /// clockwise when you look along the axis.
    /// </summary>
    public Vec3 RotateAbout(Vec3 unitAxis, double radians)
    {
        double c = Math.Cos(radians), s = Math.Sin(radians);
        return this * c + unitAxis.Cross(this) * s + unitAxis * (unitAxis.Dot(this) * (1 - c));
    }

    /// <summary>Signed angle from this to <paramref name="other"/>, right-handed about <paramref name="unitAxis"/>.</summary>
    public double SignedAngleTo(Vec3 other, Vec3 unitAxis) => Math.Atan2(Cross(other).Dot(unitAxis), Dot(other));

    public bool IsAlmostEqualTo(Vec3 other, double tolerance = 1e-9) => (this - other).Length <= tolerance;

    public override string ToString() => $"({X:0.###}, {Y:0.###}, {Z:0.###})";
}

/// <summary>Revit's internal length unit is the foot; core geometry is in millimetres.</summary>
public static class Units
{
    public const double MmPerFoot = 304.8;

    public static double FeetToMm(double feet) => feet * MmPerFoot;

    public static double MmToFeet(double mm) => mm / MmPerFoot;

    public static Vec3 FeetToMm(Vec3 feet) => feet * MmPerFoot;

    public static Vec3 MmToFeet(Vec3 mm) => mm * (1.0 / MmPerFoot);
}

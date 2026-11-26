using CSharpFunctionalExtensions;

namespace Norsyn.Instruments.Domain;

/// <summary>
/// A turn in degrees, always kept in [0°, 360°). Around the pipe, 0° is up and the angle grows clockwise
/// when you look downstream (the pipe's draw direction), so 90° is right and 270° is left. A part's Roll uses the same
/// rule about its connection axis.
/// </summary>
public readonly record struct Angle
{
    private Angle(double degrees) => Degrees = degrees;

    /// <summary>Degrees in [0, 360).</summary>
    public double Degrees { get; }

    public double Radians => Degrees * Math.PI / 180.0;

    public static Angle Zero => default;

    /// <summary>Wraps any finite number of degrees into [0, 360). A non-finite value is a defect in the caller.</summary>
    public static Angle FromDegrees(double degrees)
    {
        if (!double.IsFinite(degrees))
            throw new ArgumentOutOfRangeException(nameof(degrees), degrees, "An angle must be a finite number.");
        double wrapped = degrees % 360.0;
        if (wrapped < 0) wrapped += 360.0;
        if (wrapped >= 360.0) wrapped -= 360.0; // -1e-15 + 360 rounds to 360
        return new Angle(wrapped == 0 ? 0 : wrapped); // also turns -0 into 0
    }

    public static Angle FromRadians(double radians) => FromDegrees(radians * 180.0 / Math.PI);

    /// <summary>For values typed by a person or read from a file: must already be in [0, 360).</summary>
    public static Result<Angle, InstrumentsError> Create(double degrees, string what) =>
        double.IsFinite(degrees) && degrees >= 0 && degrees < 360
            ? new Angle(degrees == 0 ? 0 : degrees)
            : InstrumentsError.Validation("angle.range", $"{what} must be from 0° up to (not including) 360°, not {degrees:0.###}°.");

    public static Angle operator +(Angle a, Angle b) => FromDegrees(a.Degrees + b.Degrees);

    /// <summary>360° − this. A pipe drawn the other way sees the same world direction at the mirrored angle.</summary>
    public Angle Mirrored => FromDegrees(360.0 - Degrees);

    /// <summary>The nearest multiple of the step (a half step rounds up), wrapped into [0, 360).</summary>
    public Angle SnapTo(SnapStep step)
    {
        int s = (int)step;
        return FromDegrees(Math.Round(Degrees / s, MidpointRounding.AwayFromZero) * s);
    }

    public override string ToString() => $"{Degrees:0.#}°";
}

/// <summary>The jig's snap steps (place panel: 5 / 10 / 15 / 45 / 90°).</summary>
public enum SnapStep
{
    Five = 5,
    Ten = 10,
    Fifteen = 15,
    FortyFive = 45,
    Ninety = 90,
}

public static class SnapSteps
{
    public static IReadOnlyList<SnapStep> All { get; } = [SnapStep.Five, SnapStep.Ten, SnapStep.Fifteen, SnapStep.FortyFive, SnapStep.Ninety];
}

/// <summary>A direction along the pipe axis. Used for the lean of an angled chain and for a row's direction.</summary>
public enum AlongPipe
{
    /// <summary>With the pipe's draw direction.</summary>
    Downstream = 1,
    /// <summary>Against the pipe's draw direction.</summary>
    Upstream = -1,
}

public static class AlongPipeExtensions
{
    public static AlongPipe Flipped(this AlongPipe value) => value == AlongPipe.Downstream ? AlongPipe.Upstream : AlongPipe.Downstream;

    /// <summary>+1 downstream, −1 upstream.</summary>
    public static int Sign(this AlongPipe value) => (int)value;
}

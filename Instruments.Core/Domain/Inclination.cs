using CSharpFunctionalExtensions;

namespace Norsyn.Instruments.Domain;

/// <summary>
/// The angle between an instrument's chain axis and the pipe centre line: 90° is the normal (radial) case, 45° the
/// angled thermowell case (owner decision 4: a 45° instrument simply builds its dummy pipe at 45°).
/// </summary>
public readonly record struct Inclination
{
    public const double MinDegrees = 10;
    public const double MaxDegrees = 90;

    private Inclination(double degrees) => Degrees = degrees;

    public double Degrees { get; }

    public double Radians => Degrees * Math.PI / 180.0;

    public static Inclination Normal { get; } = new(90);

    public static Inclination FortyFive { get; } = new(45);

    /// <summary>True for 90°: the chain is radial and has no lean.</summary>
    public bool IsNormal => Degrees == MaxDegrees;

    public static Result<Inclination, InstrumentsError> Create(double degrees) =>
        double.IsFinite(degrees) && degrees >= MinDegrees && degrees <= MaxDegrees
            ? new Inclination(degrees)
            : InstrumentsError.Validation("inclination.range",
                $"Inclination must be from {MinDegrees:0}° to {MaxDegrees:0}° to the pipe centre line, not {degrees:0.###}°.");

    public override string ToString() => $"{Degrees:0.#}°";
}

namespace Norsyn.Instruments.Domain;

/// <summary>The words the place panel shows under the big angle readout.</summary>
public static class AngleText
{
    /// <summary>Rounded to the readout's 0.1° first, so 89.96° reads "Right, …" and 359.96° reads "Up".</summary>
    public static string Describe(Angle angle) => (Math.Round(angle.Degrees, 1) % 360) switch
    {
        0 => "Up",
        90 => "Right, looking downstream",
        180 => "Down",
        270 => "Left, looking downstream",
        double d => $"{d:0.#}° from up, clockwise",
    };

    /// <summary>The lean row text, as in the mockup: "Tip points upstream".</summary>
    public static string Describe(AlongPipe lean) => lean switch
    {
        AlongPipe.Downstream => "Tip points downstream",
        AlongPipe.Upstream => "Tip points upstream",
        _ => throw new ArgumentOutOfRangeException(nameof(lean), lean, null),
    };
}

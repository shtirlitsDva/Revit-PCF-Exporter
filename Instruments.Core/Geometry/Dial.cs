using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Geometry;

/// <summary>
/// The panel dial: an end view of the pipe looking downstream, 0° at the top, clockwise. Screen y grows DOWN here
/// (WPF and SVG), as in the artifact's dial.
/// </summary>
public static class Dial
{
    /// <summary>The snapped angle of a click at (dx, dy) from the dial centre.</summary>
    public static Angle AngleAt(double dx, double dyDown, SnapStep step) =>
        Angle.FromRadians(Math.Atan2(dx, -dyDown)).SnapTo(step);

    /// <summary>Where angle θ sits on a circle of the given radius, relative to the centre.</summary>
    public static (double X, double YDown) PointAt(Angle angle, double radius) =>
        (radius * Math.Sin(angle.Radians), -radius * Math.Cos(angle.Radians));
}

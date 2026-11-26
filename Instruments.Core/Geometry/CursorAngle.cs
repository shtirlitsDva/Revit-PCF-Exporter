using Norsyn.Instruments.Domain;

namespace Norsyn.Instruments.Geometry;

/// <summary>The view's screen axes as world unit vectors. <see cref="Forward"/> points INTO the screen.</summary>
/// <remarks>Revit's View.ViewDirection points towards the viewer, so the edge passes its negation as Forward.</remarks>
public readonly record struct ViewBasis(Vec3 Right, Vec3 Up, Vec3 Forward);

/// <summary>The cursor minus the picked point, measured along the view's Right and Up (y grows upwards). Any unit.</summary>
public readonly record struct ScreenOffset(double X, double Y);

/// <summary>What the cursor asks for. <see cref="PipeFlatOnScreen"/> drives the panel note of owner decision 11.</summary>
public readonly record struct CursorReading(Angle Angle, bool PipeFlatOnScreen);

/// <summary>
/// Cursor → angle around the pipe (spec, placement step 3). Ported from the approved artifact's jig simulation
/// (<c>angleFromCursor</c>): the cursor offset d is solved against the pipe's cross-section as projected on screen,
/// d = a·U' + b·V', θ = atan2(b, a). When the pipe lies flat on screen (|A·forward| &lt; 0.2) the cross-section is a
/// line, so the cursor only picks a side: of U' and V' the longer one on screen, and its + or − end (decision 11).
/// </summary>
public static class CursorAngle
{
    public const double FlatOnScreenThreshold = 0.2;

    /// <summary>The pipe lies flat on screen (plan, elevation): the cursor only picks a side (decision 11).</summary>
    public static bool IsFlatOnScreen(PipeFrame pipe, ViewBasis view) =>
        Math.Abs(pipe.Axis.Dot(view.Forward)) < FlatOnScreenThreshold;

    public static CursorReading Read(PipeFrame pipe, ViewBasis view, ScreenOffset cursor, SnapStep step)
    {
        (double X, double Y) u = (pipe.Up.Dot(view.Right), pipe.Up.Dot(view.Up));
        (double X, double Y) v = (pipe.Right.Dot(view.Right), pipe.Right.Dot(view.Up));

        if (!IsFlatOnScreen(pipe, view))
        {
            double det = u.X * v.Y - u.Y * v.X;
            double a = (cursor.X * v.Y - cursor.Y * v.X) / det;
            double b = (u.X * cursor.Y - u.Y * cursor.X) / det;
            return new CursorReading(Angle.FromRadians(Math.Atan2(b, a)).SnapTo(step), PipeFlatOnScreen: false);
        }

        bool upIsLonger = Math.Sqrt(u.X * u.X + u.Y * u.Y) > Math.Sqrt(v.X * v.X + v.Y * v.Y);
        (double X, double Y) w = upIsLonger ? u : v;
        double baseDegrees = upIsLonger ? 0 : 90;
        double towards = cursor.X * w.X + cursor.Y * w.Y;
        return new CursorReading(Angle.FromDegrees(towards >= 0 ? baseDegrees : baseDegrees + 180).SnapTo(step), PipeFlatOnScreen: true);
    }
}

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

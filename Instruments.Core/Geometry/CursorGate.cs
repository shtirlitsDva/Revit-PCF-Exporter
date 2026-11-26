using CSharpFunctionalExtensions;

namespace Norsyn.Instruments.Geometry;

/// <summary>
/// The jig follows the cursor only after the cursor has moved away from where the pick left it (Mockup B turns the
/// preview on pointer movement). The cursor still rests on the picked pipe then, so its angle is noise; following it at
/// once would throw away the remembered angle (decision 7) before the user has moved. Once open, the gate stays open,
/// also for the reading taken at the placing click.
/// </summary>
public sealed class CursorGate(Maybe<ScreenPixel> start)
{
    /// <summary>How far the cursor must move, in screen pixels, before the jig follows it.</summary>
    public const double DeadZonePx = 4;

    private Maybe<ScreenPixel> start = start;
    private bool open;

    public bool IsOpen => open;

    /// <summary>Whether the jig may follow this cursor position. The first position seen is the start when none was known.</summary>
    public bool Lets(ScreenPixel cursor)
    {
        if (open) return true;
        if (start.HasNoValue)
        {
            start = cursor;
            return false;
        }
        double dx = cursor.X - start.Value.X, dy = cursor.Y - start.Value.Y;
        open = Math.Sqrt(dx * dx + dy * dy) >= DeadZonePx;
        return open;
    }
}
